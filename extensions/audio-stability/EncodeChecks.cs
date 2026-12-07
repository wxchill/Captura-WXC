using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Reflection;
using Captura;
using Captura.Audio;
using Captura.Models;
using CapturaAudioStability;
class EncodeChecks {
 static void Need(bool ok,string message){if(!ok)throw new Exception(message);}
 static int Main(string[] args){try{
  string root=AppDomain.CurrentDomain.BaseDirectory,outFile=Path.Combine(root,"synthetic-audio.mp4");
  var settings=new FFmpegSettings{FolderPath=Path.GetFullPath(args[0]),Resize=false};settings.X264.Preset="ultrafast";settings.X264.PixelFormat="yuv420p";
  var kernel=(Ninject.IKernel)typeof(ServiceProvider).GetProperty("Kernel",BindingFlags.Static|BindingFlags.NonPublic).GetValue(null,null);
  kernel.Bind<FFmpegSettings>().ToConstant(settings);kernel.Bind<IClipboardService>().ToConstant(new Clipboard());kernel.Bind<FFmpegLog>().ToSelf().InSingletonScope();
  var audio=new Tone(Path.Combine(root,"reference.pcm"));var image=new Image();
  var writer=FFmpegItem.x264.GetVideoFileWriter(new VideoWriterArgs{FileName=outFile,ImageProvider=image,FrameRate=6,VideoQuality=49,AudioQuality=50,AudioProvider=audio});
  var delayed=new DelayedWriter(writer);Exception failure=null;var recorder=new Screna.Recorder(delayed,image,6,audio);recorder.ErrorOccurred+=delegate(Exception e){failure=e;};
  new Thread(new ThreadStart(delegate{Thread.Sleep(60000);Console.Error.WriteLine("FAIL: synthetic recording watchdog");Environment.Exit(3);})){IsBackground=true}.Start();
  recorder.Start();Thread.Sleep(4200);recorder.Stop();Need(delayed.Bytes==audio.Bytes,"Pause did not drain all queued sound");long paused=delayed.Bytes;Thread.Sleep(300);Need(paused==delayed.Bytes,"Audio continued through pause");
  recorder.Start();Thread.Sleep(4300);recorder.Dispose();Need(failure==null,"Recorder error: "+failure);Need(delayed.Bytes==audio.Bytes && audio.Bytes>1400000,"Final sound blocks were lost");
  Console.WriteLine("PASS: real Recorder + FFmpeg H.264/AAC, 1920x1080 at 6 fps, synthetic stereo tones, delayed audio writes, pause/resume and complete tail. PCM bytes="+audio.Bytes);
  File.WriteAllText(Path.Combine(root,"encode-log.txt"),String.Join(Environment.NewLine,ServiceProvider.Get<FFmpegLog>().LogItems.Select(i=>i.Content)));
  return 0;
 }catch(Exception e){Console.Error.WriteLine(e);return 1;}}
 class Tone:IAudioProvider {
  readonly object gate=new object();readonly ManualResetEventSlim run=new ManualResetEventSlim();readonly Thread thread;readonly FileStream reference;readonly Stopwatch clock=Stopwatch.StartNew();bool ended;long sample,due;public long Bytes;
  public event EventHandler<DataAvailableEventArgs> DataAvailable;public WaveFormat WaveFormat{get{return new WaveFormat(44100,16,2);}}
  public Tone(string path){reference=File.Create(path);thread=new Thread(Produce){IsBackground=true};thread.Start();}
  void Produce(){IntPtr pointer=System.Runtime.InteropServices.Marshal.AllocHGlobal(3528);try{while(true){run.Wait();int delay;lock(gate){if(ended)return;if(!run.IsSet)continue;var data=new byte[3528];for(int i=0;i<882;i++,sample++){short left=(short)(6000*Math.Sin(2*Math.PI*440*sample/44100)),right=(short)(6000*Math.Sin(2*Math.PI*660*sample/44100));Buffer.BlockCopy(BitConverter.GetBytes(left),0,data,i*4,2);Buffer.BlockCopy(BitConverter.GetBytes(right),0,data,i*4+2,2);}reference.Write(data,0,data.Length);System.Runtime.InteropServices.Marshal.Copy(data,0,pointer,data.Length);if(!AudioDispatch.Capture(this,DataAvailable,pointer,data.Length))throw new Exception("Audio callback rejected data");Bytes+=data.Length;due+=20;delay=(int)Math.Max(0,due-clock.ElapsedMilliseconds);}if(delay>0)Thread.Sleep(delay);}}finally{System.Runtime.InteropServices.Marshal.FreeHGlobal(pointer);}}
  public void Start(){lock(gate){due=clock.ElapsedMilliseconds;run.Set();}}public void Stop(){lock(gate)run.Reset();}
  public void Dispose(){lock(gate){ended=true;run.Set();}thread.Join(2000);AudioDispatch.Complete(this);reference.Dispose();}
 }
 class DelayedWriter:IVideoFileWriter {readonly IVideoFileWriter writer;int blocks;public long Bytes;public DelayedWriter(IVideoFileWriter value){writer=value;}public bool SupportsAudio{get{return true;}}public void WriteFrame(IBitmapFrame f){writer.WriteFrame(f);}public void WriteAudio(byte[] b,int n){if(++blocks%13==0)Thread.Sleep(70);writer.WriteAudio(b,n);Interlocked.Add(ref Bytes,n);}public void Dispose(){writer.Dispose();}}
 class Image:IImageProvider {public int Width{get{return 1920;}}public int Height{get{return 1080;}}public IBitmapFrame Capture(){return new Frame();}public void Dispose(){}}
 class Frame:IBitmapFrame {public int Width{get{return 1920;}}public int Height{get{return 1080;}}public void CopyTo(byte[] b,int n){for(int i=0;i<n;i+=4){b[i]=70;b[i+1]=130;b[i+2]=190;b[i+3]=255;}}public void SaveGif(Stream s){throw new NotSupportedException();}public IBitmapEditor GetEditor(){throw new NotSupportedException();}public void Dispose(){}}
 class Clipboard:IClipboardService {public bool HasText{get{return false;}}public bool HasImage{get{return false;}}public string GetText(){return "";}public void SetText(string s){}public System.Drawing.Image GetImage(){return null;}public void SetImage(System.Drawing.Image i){}}
}
