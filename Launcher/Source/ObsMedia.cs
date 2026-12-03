using System;
using System.IO;
using System.Linq;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace WidgetLauncher;

public sealed partial class ObsBridge
{
 public const long MaxMediaBytes=100*1024*1024;
 public System.Collections.Generic.KeyValuePair<string,string>[] MediaItems(bool includeHidden=false){lock(gate)return Settings.Media.Where(x=>ObsAppearance.ValidMediaId(x.Key)&&(includeHidden||!Settings.HiddenMedia.Contains(x.Key))).OrderBy(x=>x.Value).ToArray();}
 public bool IsMediaListed(string id){lock(gate)return ObsAppearance.ValidMediaId(id)&&Settings.Media.ContainsKey(id)&&!Settings.HiddenMedia.Contains(id);}
 // The picker is a library, not the owner of files used by live overlays, presets or undo.
 public void RemoveMediaFromList(string id){lock(gate){
  if(!ObsAppearance.ValidMediaId(id)||!Settings.Media.ContainsKey(id))throw new InvalidDataException("Выберите загруженный файл.");
  if(!Settings.HiddenMedia.Add(id))return;
  try{Save();}catch{Settings.HiddenMedia.Remove(id);throw;}
 }}
 public string? MediaPath(string id,bool poster=false){lock(gate){
  if(!ObsAppearance.ValidMediaId(id)||!Settings.Media.ContainsKey(id))return null;
  string path=Path.Combine(manager.Root,"Data","ObsMedia",id+(poster?".poster.png":""));WidgetManager.RejectLinks(path);
  return File.Exists(path)&&new FileInfo(path).Length is >0 and <=MaxMediaBytes?path:null;
 }}
 public string ImportMedia(string source){
  string ext=Path.GetExtension(source).ToLowerInvariant();if(ext==".jpeg")ext=".jpg";
  bool video=ext is ".mp4" or ".webm";
  if(!new[]{".png",".jpg",".bmp",".gif",".mp4",".webm"}.Contains(ext))throw new InvalidDataException("Выберите PNG, JPG, BMP, GIF, MP4 или WebM.");
  // A user-selected source may live in OneDrive; only destination paths must reject links.
  using var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read);
  long limit=video?MaxMediaBytes:PresetStore.MaximumMediaBytes;
  if(input.Length<12||input.Length>limit)throw new InvalidDataException(video?"Видео должно быть не больше 100 МБ.":"Изображение или GIF должно быть не больше 20 МБ.");
  byte[] signature=new byte[(int)Math.Min(input.Length,4096)];input.ReadExactly(signature);input.Position=0;
  if(video){bool valid=ext==".mp4"?Encoding.ASCII.GetString(signature,4,4)=="ftyp":signature[0]==0x1a&&signature[1]==0x45&&signature[2]==0xdf&&signature[3]==0xa3&&Encoding.ASCII.GetString(signature).Contains("webm",StringComparison.Ordinal);
   if(!valid)throw new InvalidDataException("Содержимое видео не соответствует MP4/WebM.");
  }
  byte[]? poster=null;
  if(!video){byte[] bytes=new byte[input.Length];input.ReadExactly(bytes);input.Position=0;PresetStore.ValidateMedia(bytes,ext);
   using var image=new MemoryStream(bytes);var decoder=BitmapDecoder.Create(image,BitmapCreateOptions.PreservePixelFormat,BitmapCacheOption.OnDemand);
   var size=PresetStore.ValidateMediaFrames(decoder,ext);if(ext==".gif"&&(long)size.Width*size.Height*decoder.Frames.Count>8_000_000)throw new InvalidDataException("GIF слишком большой: уменьшите разрешение или число кадров (суммарно до 8 млн пикселей).");
   var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(decoder.Frames[0]));using var png=new MemoryStream();encoder.Save(png);poster=png.ToArray();
  }
  string id=Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant()+ext;input.Position=0;
  lock(gate){
   string folder=Path.Combine(manager.Root,"Data","ObsMedia");WidgetManager.RejectLinks(folder);Directory.CreateDirectory(folder);
   string path=Path.Combine(folder,id),posterPath=path+".poster.png",temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
   WidgetManager.RejectLinks(path);WidgetManager.RejectLinks(posterPath);bool existed=File.Exists(path),hadPoster=File.Exists(posterPath),wasHidden=Settings.HiddenMedia.Contains(id);Settings.Media.TryGetValue(id,out var old);
   try{
    if(!existed){using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){input.CopyTo(output);output.Flush(true);}File.Move(temp,path);}
    if(poster!=null&&!hadPoster){using var output=new FileStream(posterPath,FileMode.CreateNew,FileAccess.Write,FileShare.None);output.Write(poster);}
    Settings.Media[id]=Path.GetFileName(source);Settings.HiddenMedia.Remove(id);Save();return id;
   }catch{if(old==null)Settings.Media.Remove(id);else Settings.Media[id]=old;if(wasHidden)Settings.HiddenMedia.Add(id);if(!existed&&File.Exists(path))File.Delete(path);if(!hadPoster&&File.Exists(posterPath))File.Delete(posterPath);throw;}
   finally{if(File.Exists(temp))File.Delete(temp);}
  }
 }
 internal static bool MediaRange(string? value,long length,out long start,out long end){
  start=0;end=length-1;if(value==null)return true;
  if(!value.StartsWith("bytes=",StringComparison.OrdinalIgnoreCase)||value.Contains(','))return false;
  var pair=value[6..].Split('-');if(pair.Length!=2)return false;
  if(pair[0].Length==0){if(!long.TryParse(pair[1],out long suffix)||suffix<=0)return false;start=Math.Max(0,length-suffix);return true;}
  if(!long.TryParse(pair[0],out start)||start<0||start>=length)return false;
  if(pair[1].Length>0&&(!long.TryParse(pair[1],out end)||end<start))return false;end=Math.Min(end,length-1);return true;
 }
 async Task ServeMedia(NetworkStream stream,string path,string[] headers,bool head,CancellationToken token){
  using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,65536,true);
  string? range=headers.FirstOrDefault(x=>x.StartsWith("Range:",StringComparison.OrdinalIgnoreCase))?.Split(':',2)[1].Trim();
  bool valid=MediaRange(range,file.Length,out long start,out long end);int code=valid?(range==null?200:206):416;
  long size=valid?end-start+1:0;string type=Path.GetExtension(path) switch{".mp4"=>"video/mp4",".webm"=>"video/webm",".gif"=>"image/gif",".jpg"=>"image/jpeg",".bmp"=>"image/bmp",_=>"image/png"};
  string rangeHeader=code==206?$"Content-Range: bytes {start}-{end}/{file.Length}\r\n":code==416?$"Content-Range: bytes */{file.Length}\r\n":"";
  string response=$"HTTP/1.1 {code} {(code==200?"OK":code==206?"Partial Content":"Range Not Satisfiable")}\r\nContent-Type: {type}\r\nContent-Length: {size}\r\nAccept-Ranges: bytes\r\n{rangeHeader}Cache-Control: private, max-age=3600\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\n\r\n";
  await stream.WriteAsync(Encoding.ASCII.GetBytes(response),token);if(head||!valid)return;
  file.Position=start;byte[] buffer=new byte[65536];while(size>0){int read=await file.ReadAsync(buffer.AsMemory(0,(int)Math.Min(size,buffer.Length)),token);if(read==0)break;await stream.WriteAsync(buffer.AsMemory(0,read),token);size-=read;}
 }
}
