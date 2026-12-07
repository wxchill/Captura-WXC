using System;
using System.IO;
using System.Threading;
using System.Runtime.InteropServices;
using Captura;
using Captura.Audio;
using CapturaAudioStability;
class FailureChecks {
 static int Main(){try{
  var audio=new Source();var writer=new BrokenWriter();var recorder=new Screna.Recorder(writer,new Image(),6,audio);
  var error=new ManualResetEventSlim();Exception reported=null;recorder.ErrorOccurred+=delegate(Exception e){reported=e;error.Set();};
  IntPtr data=Marshal.AllocHGlobal(16);try{audio.Submit(data);}finally{Marshal.FreeHGlobal(data);}
  if(!error.Wait(5000) || reported==null || !reported.Message.Contains("synthetic failure"))throw new Exception("Audio error was silently swallowed");
  if(!SpinWait.SpinUntil(()=>writer.Disposed && audio.Disposed,5000))throw new Exception("Error cleanup deadlocked");
  recorder.Dispose();Console.WriteLine("PASS: audio write errors during video recording are reported and stop cleanly, without capturing devices or showing a window.");return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 class Source:IAudioProvider {public bool Disposed;public event EventHandler<DataAvailableEventArgs> DataAvailable;public WaveFormat WaveFormat{get{return new WaveFormat(44100,16,2);}}public void Submit(IntPtr p){AudioDispatch.Capture(this,DataAvailable,p,16);}public void Start(){}public void Stop(){}public void Dispose(){AudioDispatch.Complete(this);Disposed=true;}}
 class BrokenWriter:IVideoFileWriter {public bool Disposed;public bool SupportsAudio{get{return true;}}public void WriteAudio(byte[] b,int n){throw new IOException("synthetic failure");}public void WriteFrame(IBitmapFrame f){f.Dispose();}public void Dispose(){Disposed=true;}}
 class Image:IImageProvider {public int Width{get{return 320;}}public int Height{get{return 240;}}public IBitmapFrame Capture(){throw new InvalidOperationException("The image provider must never be started in this failure-only test");}public void Dispose(){}}
}
