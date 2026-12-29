using System.Windows.Threading;
namespace PhotoFlow;
public partial class Viewer
{
    [STAThread]
    public static int Main(string[] args)
    {
        bool test=args.Contains("--self-test");
        var app=new Application();
        var window=new Viewer();
        if(test)
        {
            app.ShutdownMode=ShutdownMode.OnExplicitShutdown;
            window.ShowInTaskbar=false;window.ShowActivated=false;
            window.WindowStyle=WindowStyle.None;
            window.WindowStartupLocation=WindowStartupLocation.Manual; window.Left=-20000;window.Top=-20000;
            window.Loaded+=async (_,_)=>{
                try {await window.Verify();app.Shutdown(0);}
                catch(Exception ex){File.WriteAllText("failure.txt",ex.ToString());app.Shutdown(1);}
            };
        }
        return app.Run(window);
    }

    // The diagnostic path renders only synthetic landscapes. It cannot select a phone.
    async Task Verify()
    {
        static void Assert(bool ok,string step){if(!ok)throw new Exception(step);}
        async Task WaitFor(Func<bool> condition,string label)
        {
            for(int j=0;j<500;j++){if(condition())return;await Task.Delay(30);}
            throw new Exception(label+" "+Note.Text+" "+Stats.Text);
        }
        void Snapshot(string file)
        {
            if(source is Usb)throw new Exception("USB disabled in self-test");
            UpdateLayout();
            var img=new RenderTargetBitmap((int)ActualWidth,(int)ActualHeight,96,96,PixelFormats.Pbgra32);
            img.Render(this);
            var enc=new PngBitmapEncoder();enc.Frames.Add(BitmapFrame.Create(img));
            using var st=File.Create(file);enc.Save(st);
        }
        Assert(!new Item("x","movie.mp4").Photo && new Item("z","image.JPG").Photo,"filter");
        var pixels=BitmapSource.Create(80,40,96,96,PixelFormats.Bgr32,null,new int[80*40],80*4);
        var jpeg=new JpegBitmapEncoder();
        var tag=new BitmapMetadata("jpg");
        tag.SetQuery("/app1/ifd/{ushort=274}",(ushort)6);
        jpeg.Frames.Add(BitmapFrame.Create(pixels,null,tag,null));
        using var binary=new MemoryStream();
        jpeg.Save(binary);
        var rotated=new Frame(binary.ToArray()).Decode(40);
        Assert(rotated.W==40 && rotated.H==80 && rotated.Photo.PixelWidth==20 && rotated.Photo.PixelHeight==40,"EXIF rotation");
        Assert(cache.Plan(30,-1,100).SequenceEqual(new[]{30,29,31,28,32,27,33,26,34,25,35}.Concat(Enumerable.Range(10,15).Reverse())),"direction");
        var tiny=new BufferSet{Limit=1};tiny.Put(2,new Frame(new byte[800000]));tiny.Put(3,new Frame(new byte[800000]));
        tiny.Trim([2,3]);Assert(tiny[2]!=null && tiny[3]==null,"eviction");
        Snapshot("idle.png");
        await OpenDevice(null,true);
        await WaitFor(()=>cache.Count==21 && cache[20]?.Thumb!=null,"preload");
        Assert(photos.Count==96 && Picture.Source!=null,"home");
        MoveTo(1);Assert(Picture.Source!=null,"instant next");
        MoveTo(0);await Task.Delay(120);RefreshStats();Snapshot("demo.png");
        MoveTo(30);MoveTo(60);MoveTo(85);MoveTo(42);
        await WaitFor(()=>cache.Count>=25 && cache[22]?.Thumb!=null,"reverse");
        Assert(index==42 && cache[0]==null && cache.Memory<cache.Budget,"jump");
        MoveTo(43);MoveTo(44);MoveTo(45);
        await WaitFor(()=>cache[65]?.Thumb!=null,"forward read");
        Zoom(2);Assert(zoom==2,"zoom");Fit(null,null!);
        ToggleFilm(null,null!);Assert(Film.Visibility==Visibility.Collapsed,"film");ToggleFilm(null,null!);
        await Shortcut(true);await WaitFor(()=>Picture.Source!=null,"screenshots");
        Assert(photos.Count==32 && cache[0]!.Height>cache[0]!.Width,"vertical");
        Choose(null,null!);await Explore(new Item("pic","Pictures",true));Assert(Rows.Children.Count>=3,"folders");HideSheet();
        Reverse(null,null!);await WaitFor(()=>Picture.Source!=null,"sort");Assert(photos[0].Id=="shot31","order");
        Purge();await Task.Delay(150);Assert(cache.Count==0 && Picture.Source==null,"clear");
        MoveTo(10);Reset();await Task.Delay(150);Assert(cache.Count==0 && source==null && Picture.Source==null,"disconnect");
    }
}
