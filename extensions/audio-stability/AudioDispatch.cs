using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Captura;
using Captura.Audio;

namespace CapturaAudioStability {
 public static class AudioDispatch {
  static readonly ConditionalWeakTable<object,PacketPump> pumps=new ConditionalWeakTable<object,PacketPump>();
  static readonly Task completed=Task.FromResult(0);
  static PacketPump Get(object owner){lock(pumps){PacketPump pump;if(!pumps.TryGetValue(owner,out pump)){pump=new PacketPump(owner,8*1024*1024);pumps.Add(owner,pump);}return pump;}}
  public static bool Capture(object owner,EventHandler<DataAvailableEventArgs> handler,IntPtr buffer,int length){
   // Never let managed exceptions escape through an unmanaged BASS callback.
   if(buffer==IntPtr.Zero || length<=0 || handler==null)return true;
   try{return Get(owner).Capture(handler,buffer,length);}catch{return false;}
  }
  public static void Flush(object owner){
   if(owner==null)return;PacketPump pump;lock(pumps){if(!pumps.TryGetValue(owner,out pump))return;}
   if(!pump.Flush(10000))pump.Fail(new IOException("音频写入持续阻塞，录制已停止；请检查输出设备、磁盘和编码器。"));
  }
  public static void BeforeDispose(IAudioProvider provider,EventWaitHandle capturing){
   // Called BEFORE Recorder takes its state lock. Otherwise draining an audio
   // event waiting for that same lock would deadlock shutdown.
   if(capturing!=null){try{capturing.Reset();}catch(ObjectDisposedException){}}
   if(provider==null)return;
   try{provider.Stop();}catch{}
   Flush(provider);
  }
  public static void Complete(object owner){PacketPump pump;lock(pumps){if(!pumps.TryGetValue(owner,out pump))return;}pump.Complete();}
  public static Task WriteThenComplete(Stream destination,byte[] data,int offset,int count){
   // Only the dedicated audio worker waits here, never the BASS callback.
   // Returning means this packet is fully written and can safely be released.
   lock(destination)destination.Write(data,offset,count);
   return completed;
  }
  public sealed class PacketPump {
   sealed class Packet {public byte[] Data;public EventHandler<DataAvailableEventArgs> Handler;}
   readonly object gate=new object(),owner;readonly Queue<Packet> packets=new Queue<Packet>();
   readonly int capacity;readonly Thread worker;long pendingBytes;bool busy,closed,reported;
   Exception failure;EventHandler<DataAvailableEventArgs> lastHandler;
   public PacketPump(object sender,int maximumBytes){owner=sender;capacity=maximumBytes;worker=new Thread(Run){IsBackground=true,Name="Captura ordered audio writer"};worker.Start();}
   public bool Capture(EventHandler<DataAvailableEventArgs> handler,IntPtr address,int length){
    try{
     lock(gate){
      if(closed)return false;lastHandler=handler;
      if(length>capacity || pendingBytes+length>capacity)throw new IOException("音频写入积压过多，已停止录制以避免继续生成断续的声音。请检查磁盘速度或录制负载。");
      var owned=new byte[length];Marshal.Copy(address,owned,0,length);
      packets.Enqueue(new Packet{Data=owned,Handler=handler});pendingBytes+=length;Monitor.PulseAll(gate);return true;
     }
    }catch(Exception error){Fail(error);return false;}
   }
   void Run(){
    while(true){
     Packet packet;
     lock(gate){while(packets.Count==0 && !closed)Monitor.Wait(gate);if(packets.Count==0 && closed){Monitor.PulseAll(gate);return;}packet=packets.Dequeue();busy=true;}
     try{packet.Handler(owner,new DataAvailableEventArgs(packet.Data,packet.Data.Length));}
     catch(Exception error){Fail(error);}
     finally{lock(gate){pendingBytes-=packet.Data.Length;busy=false;Monitor.PulseAll(gate);}}
    }
   }
   public bool Flush(int timeout){
    if(Thread.CurrentThread==worker)return true;
    var clock=Stopwatch.StartNew();lock(gate){
     if(failure!=null)return true; // Failure cleanup must close the blocked pipe.
     while(busy || packets.Count!=0){int remaining=timeout-(int)clock.ElapsedMilliseconds;if(remaining<=0)return false;Monitor.Wait(gate,remaining);if(failure!=null)return true;}
     return true;
    }
   }
   public void Complete(){lock(gate){closed=true;while(packets.Count>0)pendingBytes-=packets.Dequeue().Data.Length;Monitor.PulseAll(gate);}}
   public void Fail(Exception error){
    EventHandler<DataAvailableEventArgs> handler;
    lock(gate){if(reported)return;reported=true;failure=error;handler=lastHandler;closed=true;while(packets.Count>0)pendingBytes-=packets.Dequeue().Data.Length;Monitor.PulseAll(gate);}
    // Only the exceptional shutdown uses the pool; audio data never does.
    ThreadPool.QueueUserWorkItem(delegate{
     if(handler==null)return;var seen=new HashSet<object>();
     foreach(var subscriber in handler.GetInvocationList()){
      var recorder=subscriber.Target as IRecorder;if(recorder==null || !seen.Add(recorder))continue;
      var field=recorder.GetType().GetField("ErrorOccurred",BindingFlags.Instance|BindingFlags.NonPublic);
      var notification=field==null?null:field.GetValue(recorder) as Action<Exception>;
      try{recorder.Dispose();}catch{}
      try{if(notification!=null)notification(error);}catch{}
     }
    });
   }
  }
 }
}
