global using System.IO;
global using System.Windows;
global using System.Windows.Media;
global using System.Windows.Media.Imaging;
global using System.Runtime.InteropServices;
global using System.Diagnostics;
namespace PhotoFlow;

record Item(string Id,string Name,bool Folder = false,long Bytes = 0,DateTime Date = default)
{
    public bool Photo => !Folder && Path.GetExtension(Name).ToLowerInvariant() is
        ".jpg" or ".jpeg" or ".jfif" or ".png" or ".webp" or ".heic" or ".heif" or ".bmp" or ".avif";
}
interface ISource : IDisposable
{
    string Name {get;}
    List<Item> List(string parent, CancellationToken stop, Action<int>? progress=null);
    byte[] Read(Item file, CancellationToken stop);
}
sealed class Notice(string message) : Exception(message);
