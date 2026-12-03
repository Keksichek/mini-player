using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace WidgetLauncher;

// Retained across editor redraws: dragging a handle never reopens a file or restarts a clip.
public sealed class ObsBackgroundPreview:Canvas,IDisposable
{
 readonly Image image=new(){Stretch=Stretch.Fill};readonly MediaElement video=new(){LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Manual,IsMuted=true,Volume=0,Stretch=Stretch.Fill};
 readonly DispatcherTimer timer=new(DispatcherPriority.Background);readonly List<(BitmapSource Image,int Delay)> frames=new();
 string mediaId="";int frameIndex;bool isVideo,animate,disposed,failed;double sourceWidth=1,sourceHeight=1;ObsAppearance appearance=new();
 public Action<string>? ErrorChanged{get;set;}public bool Suspended{get;set;}
 public string Error{get;private set;}="";public int FrameCount=>frames.Count;public bool AnimationRunning=>timer.IsEnabled;
 public ObsBackgroundPreview(){IsHitTestVisible=false;ClipToBounds=true;Children.Add(image);Children.Add(video);
  timer.Tick+=(_,_)=>{if(frames.Count<2)return;frameIndex=(frameIndex+1)%frames.Count;image.Source=frames[frameIndex].Image;timer.Interval=TimeSpan.FromMilliseconds(frames[frameIndex].Delay);};
  video.MediaOpened+=(_,_)=>{sourceWidth=Math.Max(1,video.NaturalVideoWidth);sourceHeight=Math.Max(1,video.NaturalVideoHeight);ArrangeMedia();SyncPlayback();};
  video.MediaEnded+=(_,_)=>{video.Position=TimeSpan.Zero;SyncPlayback();};
  video.MediaFailed+=(_,_)=>{failed=true;Error="Предпросмотр видео недоступен в Windows. Проверьте этот файл в OBS; для совместимости используйте MP4 H.264 или WebM VP8/VP9.";video.Close();ErrorChanged?.Invoke(Error);};
  Loaded+=(_,_)=>SyncPlayback();Unloaded+=(_,_)=>Pause();IsVisibleChanged+=(_,_)=>SyncPlayback();
 }
 public void Configure(ObsAppearance value,ObsBridge? store){
  appearance=value.Copy();Width=appearance.Width;Height=appearance.Height;Opacity=appearance.Opacity;Background=(Brush)new BrushConverter().ConvertFromString(appearance.Background)!;
  animate=appearance.MediaAnimate&&appearance.MediaOpacity>0&&appearance.Opacity>0;
  if(mediaId!=appearance.MediaId){Pause();video.Close();video.Source=null;image.Source=null;frames.Clear();frameIndex=0;failed=false;sourceWidth=sourceHeight=1;Error="";mediaId=appearance.MediaId;isVideo=mediaId.EndsWith(".mp4")||mediaId.EndsWith(".webm");
   if(mediaId.Length>0)try{
    string file=store?.MediaPath(mediaId)??throw new IOException("Файл фона не найден. Загрузите его заново.");
    if(isVideo){video.Source=new Uri(file);video.Play();video.Pause();}
    else{using var stream=File.OpenRead(file);var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);var size=PresetStore.ValidateMediaFrames(decoder,Path.GetExtension(file));sourceWidth=size.Width;sourceHeight=size.Height;
     if(decoder is GifBitmapDecoder gif){if((long)size.Width*size.Height*gif.Frames.Count>8_000_000)throw new IOException("GIF слишком большой для предпросмотра.");DecodeGif(gif,size.Width,size.Height);}
     else{stream.Position=0;var bitmap=new BitmapImage();bitmap.BeginInit();bitmap.StreamSource=stream;bitmap.CacheOption=BitmapCacheOption.OnLoad;bitmap.DecodePixelWidth=Math.Min(1024,size.Width);bitmap.EndInit();bitmap.Freeze();frames.Add((bitmap,100));}image.Source=frames[0].Image;
    }
   }catch(Exception ex){Error="Не удалось открыть фон: "+ex.Message;}
  }
  image.Visibility=!isVideo&&mediaId.Length>0?Visibility.Visible:Visibility.Collapsed;video.Visibility=isVideo&&mediaId.Length>0?Visibility.Visible:Visibility.Collapsed;
  if(!appearance.MediaAnimate&&frames.Count>0){frameIndex=0;image.Source=frames[0].Image;}
  image.Opacity=video.Opacity=appearance.MediaOpacity;ArrangeMedia();SyncPlayback();
 }
 void ArrangeMedia(){double scale=appearance.MediaFit=="contain"?Math.Min(Width/sourceWidth,Height/sourceHeight):Math.Max(Width/sourceWidth,Height/sourceHeight);
  double w=(appearance.MediaFit=="stretch"?Width:sourceWidth*scale)*appearance.MediaScale,h=(appearance.MediaFit=="stretch"?Height:sourceHeight*scale)*appearance.MediaScale;
  foreach(FrameworkElement element in new FrameworkElement[]{image,video}){element.Width=w;element.Height=h;SetLeft(element,(Width-w)*appearance.MediaX);SetTop(element,(Height-h)*appearance.MediaY);}
 }
 void Pause(){timer.Stop();video.Pause();}
 public void SyncPlayback(){if(disposed||failed||Suspended||!IsLoaded||!IsVisible||!animate){Pause();return;}if(isVideo&&video.Source!=null)video.Play();if(frames.Count>1){timer.Interval=TimeSpan.FromMilliseconds(frames[frameIndex].Delay);timer.Start();}}
 public void Dispose(){if(disposed)return;disposed=true;Pause();video.Close();video.Source=null;image.Source=null;frames.Clear();}
 static int Metadata(BitmapMetadata? metadata,string query,int fallback){try{return metadata?.ContainsQuery(query)==true?Convert.ToInt32(metadata.GetQuery(query)):fallback;}catch{return fallback;}}
 void DecodeGif(GifBitmapDecoder decoder,int width,int height){
  var metadata=decoder.Metadata as BitmapMetadata;
  byte[] canvas=new byte[checked(width*height*4)];
  var firstMetadata=decoder.Frames[0].Metadata as BitmapMetadata;bool transparent=Metadata(firstMetadata,"/grctlext/TransparencyFlag",1)!=0;
  int backgroundIndex=Metadata(metadata,"/logscrdesc/BackgroundColorIndex",0);Color transparentPixel=Color.FromArgb(0,0,0,0),background=transparentPixel;
  if(!transparent&&decoder.Palette is { } palette&&backgroundIndex<palette.Colors.Count)background=palette.Colors[backgroundIndex];
  void Clear(int x,int y,int w,int h,Color color){for(int row=y;row<Math.Min(height,y+h);row++)for(int col=x;col<Math.Min(width,x+w);col++){int at=(row*width+col)*4;canvas[at]=color.B;canvas[at+1]=color.G;canvas[at+2]=color.R;canvas[at+3]=color.A;}}
  Clear(0,0,width,height,background);
  foreach(var frame in decoder.Frames){
   var fm=frame.Metadata as BitmapMetadata;int left=Metadata(fm,"/imgdesc/Left",0),top=Metadata(fm,"/imgdesc/Top",0);
   if(left<0||top<0||left+frame.PixelWidth>width||top+frame.PixelHeight>height)throw new IOException("Некорректная область кадра GIF.");
   int disposal=Metadata(fm,"/grctlext/Disposal",0);byte[]? previous=disposal==3?(byte[])canvas.Clone():null;
   var converted=new FormatConvertedBitmap(frame,PixelFormats.Bgra32,null,0);byte[] pixels=new byte[checked(frame.PixelWidth*frame.PixelHeight*4)];converted.CopyPixels(pixels,frame.PixelWidth*4,0);
   for(int y=0;y<frame.PixelHeight;y++)for(int x=0;x<frame.PixelWidth;x++){int from=(y*frame.PixelWidth+x)*4,to=((y+top)*width+x+left)*4;byte alpha=pixels[from+3];if(alpha==0)continue;for(int c=0;c<3;c++)canvas[to+c]=(byte)((pixels[from+c]*alpha+canvas[to+c]*(255-alpha))/255);canvas[to+3]=(byte)(alpha+canvas[to+3]*(255-alpha)/255);}
   var image=BitmapSource.Create(width,height,96,96,PixelFormats.Bgra32,null,canvas,width*4);image.Freeze();frames.Add((image,Math.Clamp(Metadata(fm,"/grctlext/Delay",10)*10,20,10000)));
   if(disposal==2)Clear(left,top,frame.PixelWidth,frame.PixelHeight,Metadata(fm,"/grctlext/TransparencyFlag",1)!=0?transparentPixel:background);
   else if(disposal==3&&previous!=null)canvas=previous;
  }
 }
}
