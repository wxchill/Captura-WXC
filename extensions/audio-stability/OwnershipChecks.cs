using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Serialization;
using System.Threading;
using Captura;
using CapturaAudioStability;
class OwnershipChecks {
 static void Need(bool value,string message){if(!value)throw new Exception(message);}
 static int Main(string[] args){try{
  string dll=Path.GetFullPath(args[0]);bool expectOld=args.Length>1 && args[1]=="old";
  var assembly=Assembly.LoadFile(dll);var type=assembly.GetType("Captura.Models.MixedAudioProvider",true);
  object provider=FormatterServices.GetUninitializedObject(type);
  type.GetField("_buffers",BindingFlags.NonPublic|BindingFlags.Instance).SetValue(provider,new List<byte[]>{new byte[0],new byte[0],new byte[0]});
  var ready=new ManualResetEventSlim();var release=new ManualResetEventSlim();var done=new CountdownEvent(16);var seen=new List<int>();
  EventHandler<DataAvailableEventArgs> handler=delegate(object sender,DataAvailableEventArgs e){ready.Set();release.Wait();Thread.Sleep(3);lock(seen)seen.Add(BitConverter.ToInt32(e.Buffer,0));done.Signal();};
  type.GetEvent("DataAvailable").AddEventHandler(provider,handler);
  var callback=type.GetMethod("Procedure",BindingFlags.NonPublic|BindingFlags.Instance);
  IntPtr memory=Marshal.AllocHGlobal(4096);
  try{
   for(int i=0;i<16;i++){Marshal.WriteInt32(memory,i);callback.Invoke(provider,new object[]{0,0,memory,4096,IntPtr.Zero});if(i==0)Need(ready.Wait(5000),"Audio consumer did not start");}
   release.Set();Need(done.Wait(10000),"Audio blocks were not all delivered");AudioDispatch.Flush(provider);AudioDispatch.Complete(provider);
   bool exact=true;for(int i=0;i<16;i++)if(seen[i]!=i)exact=false;
   Console.WriteLine("Received block IDs: "+String.Join(",",seen));
   Need(expectOld?!exact:exact,expectOld?"Negative test did not reproduce old buffer corruption":"Owned FIFO blocks were corrupted or reordered");
   Console.WriteLine(expectOld?"PASS: reproduced corruption in the installed old implementation without capturing any device.":"PASS: fixed native callback retains every block in original order under a stalled consumer.");
  }finally{release.Set();Marshal.FreeHGlobal(memory);}
  // Check bounded memory and visible failure cleanup with a synthetic recorder.
  if(!expectOld){var sink=new Sink();var pump=new AudioDispatch.PacketPump(new object(),64);IntPtr block=Marshal.AllocHGlobal(16);try{Need(pump.Capture(sink.Handle,block,16),"First enqueue");Need(sink.Entered.Wait(5000),"Slow consumer fixture");for(int i=0;i<5;i++)pump.Capture(sink.Handle,block,16);Need(sink.Failed.Wait(5000) && sink.Disposed,"Overflow was not surfaced and stopped");pump.Complete();}finally{sink.Release.Set();Marshal.FreeHGlobal(block);}}
  return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 class Sink:IRecorder {
  public ManualResetEventSlim Entered=new ManualResetEventSlim(),Release=new ManualResetEventSlim(),Failed=new ManualResetEventSlim();public bool Disposed;
  public event Action<Exception> ErrorOccurred;
  public Sink(){ErrorOccurred+=delegate{Failed.Set();};}
  public void Handle(object sender,DataAvailableEventArgs e){Entered.Set();Release.Wait();}
  public void Start(){}public void Stop(){}public void Dispose(){Disposed=true;Release.Set();}
 }
}
