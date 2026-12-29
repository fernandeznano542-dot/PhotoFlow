using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using KeyCode=System.Windows.Input.Key;
namespace PhotoFlow;
public partial class Viewer:Window
{
    readonly BufferSet cache=new();
    List<Item> photos=[];
    int index=-1,direction=1,screenEdge=1920;
    // One USB transfer at a time. Reuse a pending read if a key press moves
    // onto that very photo; discard it immediately on an unrelated jump.
    (string Id, CancellationTokenSource Stop, Task<byte[]> Task)? pending;
    void CancelRead()
    {
        pending?.Stop.Cancel();
        pending=null;
    }
    async Task<byte[]> Fetch(ISource src, Item item,CancellationToken ct)
    {
        if(pending is not { } work || work.Id!=item.Id)
        {
            CancelRead();
            var stop=new CancellationTokenSource();
            pending=work=(item.Id,stop,OnDevice(()=>src.Read(item,stop.Token),stop.Token));
        }
        try {return await work.Task;}
        finally
        {
            if(!ct.IsCancellationRequested && pending?.Task==work.Task)pending=null;
        }
    }
    bool reversed,film=true,hidden,full,drag;
    double zoom=1,rate;
    Point anchor;
    WindowState oldState;
    readonly Dictionary<int,Image> thumbnails=[];
    readonly DispatcherTimer monitor=new(){Interval=TimeSpan.FromSeconds(2)};
    readonly DispatcherTimer hideTimer=new(){Interval=TimeSpan.FromSeconds(3)};
    static Visibility Show(bool yes)=>yes?Visibility.Visible:Visibility.Collapsed;
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h,int attribute,ref int value,int length);
    public Viewer()
    {
        InitializeComponent();
        Reset();
        SourceInitialized+=(_,_)=>{int on=1;DwmSetWindowAttribute(new WindowInteropHelper(this).Handle,20,ref on,4);};
        monitor.Tick+=async (_,_)=>await Watch();monitor.Start();
        hideTimer.Tick+=(_,_)=>{hideTimer.Stop();if(full && index>=0 && !drag && !Header.IsMouseOver && !Film.IsMouseOver){hidden=true;UpdateControls();}};
        PreviewKeyDown+=Keys;
        Stage.MouseWheel+=(_,e)=>Zoom(e.Delta>0?1.25:.8,e.GetPosition(Stage));
        Stage.MouseLeftButtonDown+=(_,e)=>{
            if(index<0 || e.Handled)return;
            if(e.ClickCount==2){ToggleFull(null,null!);return;}
            if(zoom>1){drag=true;anchor=e.GetPosition(Stage);Stage.CaptureMouse();}
        };
        Stage.MouseLeftButtonUp+=(_,_)=>{drag=false;Stage.ReleaseMouseCapture();};
        Stage.LostMouseCapture+=(_,_)=>drag=false;
        PreviewMouseMove+=(_,e)=>{
            if(full){if(hidden && e.GetPosition(this).Y<35){hidden=false;UpdateControls();}AutoHide();}
            if(!drag)return;
            var p=e.GetPosition(Stage);Pan.X+=p.X-anchor.X;Pan.Y+=p.Y-anchor.Y;anchor=p;ClampPan();
        };
        Stage.SizeChanged+=(_,_)=>{LayoutImage();if(index>=0)Filmstrip();};
        Shade.MouseLeftButtonDown+=(_,e)=>{if(e.OriginalSource==Shade)HideSheet();};
        Closed+=(_,_)=>{monitor.Stop();hideTimer.Stop();Reset();};
    }
    void ShowNote(string text){Note.Text=text;Message.Visibility=Show(text.Length>0);}
    void ClearPicture()
    {
        CancelRead();
        Picture.Source=null;Strip.Children.Clear();thumbnails.Clear();cache.Clear();
        zoom=1;Pan.X=Pan.Y=rate=0;
    }
    void Purge()
    {
        load.Cancel();ClearPicture();Stats.Text="";Info.Text="";ScaleLabel.Content="适应";
        ShowNote("缓存已清空。按 Enter 重新读取当前照片，或直接翻页。");
    }
    void UpdateControls()
    {
        bool viewed=index>=0;
        if(!viewed)hidden=false;
        Header.Visibility=Bottom.Visibility=Show(!hidden);
        Film.Visibility=Show(!hidden&&viewed&&film);
        Prev.Visibility=Show(!hidden&&index>0);
        Next.Visibility=Show(!hidden&&viewed&&index<photos.Count-1);
        Order.IsEnabled=viewed; Order.Content=reversed?"最早在前":"最新在前";
        Position.Text=viewed?$"{index+1:N0}   /   {photos.Count:N0}":"";
        if(!viewed)ScaleLabel.Content="适应";
    }
    void MoveTo(int i)
    {
        if(i<0||i>=photos.Count)return;
        if(index<0)direction=1;else if(i!=index)direction=Math.Sign(i-index);
        index=i;zoom=1;Pan.X=Pan.Y=0;
        load.Cancel();Picture.Source=null;
        if(pending?.Id!=photos[i].Id)CancelRead();
        screenEdge=(int)Math.Clamp(Math.Max(Stage.ActualWidth,Stage.ActualHeight)*VisualTreeHelper.GetDpi(this).DpiScaleX,1600,3840);
        Info.Text=photos[i].Name; UpdateControls();Filmstrip();
        if(cache[i]?.Screen!=null)Display();else ShowNote("读取中…");
        Restart();
    }
    void Restart()
    {
        if(index<0 || source==null)return;
        load.Cancel();load=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        _=Populate(source,load.Token);
    }
    void Filmstrip()
    {
        Strip.Children.Clear();thumbnails.Clear();
        if(index<0 || !film || hidden)return;
        int slots=Math.Max(3,(int)((ActualWidth-26)/94));if(slots%2==0)slots--;
        int start=Math.Clamp(index-slots/2,0,Math.Max(0,photos.Count-slots));
        for(int j=start;j<Math.Min(photos.Count,start+slots);j++)
        {
            int n=j;
            var image=new Image{Source=cache[n]?.Thumb,Stretch=Stretch.UniformToFill,Width=80,Height=56,Opacity=n==index?1:.74};
            thumbnails[n]=image;
            var box=new Grid{Width=80,Height=56,ClipToBounds=true,Background=new SolidColorBrush(Color.FromRgb(33,38,45))};
            box.Children.Add(new TextBlock{Text=(n+1).ToString(),VerticalAlignment=VerticalAlignment.Center,
                HorizontalAlignment=HorizontalAlignment.Center,Foreground=(Brush)FindResource("Muted")});
            box.Children.Add(image);
            var shell=new Border{BorderBrush=n==index?(Brush)FindResource("Accent"):Brushes.Transparent,CornerRadius=new CornerRadius(6),
                BorderThickness=new Thickness(2),Padding=new Thickness(3),Child=box,Margin=new Thickness(2,0,2,0),Cursor=Cursors.Hand,ToolTip=photos[n].Name};
            shell.MouseLeftButtonDown+=(_,e)=>{e.Handled=true;MoveTo(n);};
            Strip.Children.Add(shell);
        }
    }
    async Task Populate(ISource src,CancellationToken ct)
    {
        int here=index;
        var order=cache.Plan(here,direction,photos.Count).ToArray();
        cache.Trim(order);
        try
        {
            // Give key repeat a short window to supersede an uncached request.
            if(cache[here]==null && pending?.Id!=photos[here].Id)await Task.Delay(55,ct);
            foreach(int n in order)
            {
                ct.ThrowIfCancellationRequested();
                try
                {
                    var f=cache[n];
                    if(f?.Failed==true && n!=here)continue;
                    if(f==null||f.Failed)
                    {
                        var item=photos[n];
                        if(n!=here && cache.Memory+item.Bytes>cache.Budget)break;
                        var clock=Stopwatch.StartNew();
                        var raw=await Fetch(src,item,ct);
                        ct.ThrowIfCancellationRequested();
                        rate=raw.Length/1048576.0/Math.Max(.001,clock.Elapsed.TotalSeconds);
                        f=new Frame(raw);cache.Put(n,f);
                    }
                    if(Math.Abs(n-here)<=2 && f.Screen==null)
                    {
                        int edge=screenEdge;
                        var decoded=await Task.Run(()=>f.Decode(edge),ct);
                        ct.ThrowIfCancellationRequested();
                        f.Screen=decoded.Photo;f.Width=decoded.W;f.Height=decoded.H;
                    }
                    if(n==here)
                    {
                        Display();
                        if(zoom>1 && f.Original==null && f.Screen!=null && f.Width>f.Screen.PixelWidth)
                        {
                            long bytes=(long)f.Width*f.Height*4;
                            cache.Trim(order,bytes);
                            if(bytes+cache.Memory<=cache.Budget)
                            {
                                var large=await Task.Run(()=>f.Decode(0),ct);
                                ct.ThrowIfCancellationRequested();f.Original=large.Photo;Display();
                            }
                            else ShowNote("原始像素超出缓存预算，继续使用屏幕预览。");
                        }
                    }
                    if(f.Thumb==null)
                    {
                        var thumb=await Task.Run(()=>f.Decode(192).Photo,ct);
                        ct.ThrowIfCancellationRequested();f.Thumb=thumb;
                    }
                    if(thumbnails.TryGetValue(n,out var image))image.Source=f.Thumb;
                    cache.Trim(order);
                    RefreshStats();
                    if(cache[n]==null)break;
                }
                catch(OperationCanceledException){throw;}
                catch(Exception ex)
                {
                    ct.ThrowIfCancellationRequested();
                    cache.Put(n,new Frame([]){Failed=true});
                    if(n==here)
                    {
                        ShowNote(ex is COMException or Notice ? Explain(ex) :
                            "无法读取此图。请检查连接或系统图片解码器，按 Enter 重试，或翻到下一张。");
                    }
                    if(ex is OutOfMemoryException or COMException)break;
                }
            }
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!ct.IsCancellationRequested)ShowNote(Explain(ex));}
    }
    void RefreshStats()
    {
        Stats.Text=$"缓存 {cache.Count} 张    ·    {cache.Memory/1048576.0:F0} / {cache.Limit} MB"+
            (source is Usb && rate>0?$"    ·    {rate:F1} MB/s":"");
    }
    void Display()
    {
        if(cache[index] is not {Screen:not null} f)return;
        Picture.Source=zoom>1?f.Original??f.Screen:f.Screen;
        Info.Text=$"{photos[index].Name}    ·    {f.Width} × {f.Height}";
        ShowNote("");LayoutImage();
    }
    double FitRatio(Frame f)=>Math.Min(Stage.ActualWidth/f.Width,Stage.ActualHeight/f.Height);
    void LayoutImage()
    {
        if(cache[index] is not {Screen:not null} f||Stage.ActualWidth<1)return;
        double ratio=FitRatio(f)*zoom;
        Picture.Width=f.Width*ratio;Picture.Height=f.Height*ratio;
        ScaleLabel.Content=zoom==1?"适应":$"{ratio*VisualTreeHelper.GetDpi(this).DpiScaleX:P0}";
        ClampPan();
    }
    void ClampPan()
    {
        double x=Math.Max(0,(Picture.Width-Stage.ActualWidth)/2),y=Math.Max(0,(Picture.Height-Stage.ActualHeight)/2);
        Pan.X=Math.Clamp(Pan.X,-x,x);Pan.Y=Math.Clamp(Pan.Y,-y,y);
    }
    void Zoom(double step,Point? cursor=null)
    {
        if(cache[index]?.Screen==null)return;
        double old=zoom;zoom=Math.Clamp(zoom*step,.1,24);
        double k=zoom/old;
        Pan.X=Pan.X*k+(1-k)*((cursor?.X??Stage.ActualWidth/2)-Stage.ActualWidth/2);
        Pan.Y=Pan.Y*k+(1-k)*((cursor?.Y??Stage.ActualHeight/2)-Stage.ActualHeight/2);
        Display();if(old<=1 && zoom>1)Restart();
    }
    void Fit(object? s,RoutedEventArgs e)
    {
        if(cache[index] is not {Screen:not null} f)return;
        double target=zoom==1 ? 1/(FitRatio(f)*VisualTreeHelper.GetDpi(this).DpiScaleX) : 1;
        Zoom(target/zoom);
    }
    void Smaller(object? s,RoutedEventArgs e)=>Zoom(.8);
    void Bigger(object? s,RoutedEventArgs e)=>Zoom(1.25);
    void Previous(object? s,RoutedEventArgs e)=>MoveTo(index-1);
    void Following(object? s,RoutedEventArgs e)=>MoveTo(index+1);
    void Reverse(object? s,RoutedEventArgs e)
    {
        if(index<0)return;
        reversed=!reversed;photos.Reverse();ClearPicture();index=-1;MoveTo(0);
    }
    void ToggleFilm(object? s,RoutedEventArgs e){film=!film;UpdateControls();Filmstrip();}
    void AutoHide(){hideTimer.Stop();if(full)hideTimer.Start();}
    void ToggleFull(object? s,RoutedEventArgs e)
    {
        if(!full)
        {
            oldState=WindowState;WindowState=WindowState.Normal;WindowStyle=WindowStyle.None;
            ResizeMode=ResizeMode.NoResize;WindowState=WindowState.Maximized;full=true;
        }
        else
        {
            WindowState=WindowState.Normal;WindowStyle=WindowStyle.SingleBorderWindow;
            ResizeMode=ResizeMode.CanResize;WindowState=oldState;full=false;
        }
        hidden=false;UpdateControls();AutoHide();
    }
    void Keys(object? s,KeyEventArgs e)
    {
        if(e.Key==KeyCode.Escape)
        {
            if(Shade.IsVisible)HideSheet();
            else if(full)ToggleFull(null,null!);
            else {hidden=false;UpdateControls();}
            e.Handled=true;return;
        }
        if(Shade.IsVisible)return;
        if(e.Key==KeyCode.F11){ToggleFull(null,null!);e.Handled=true;return;}
        if(index<0)return;
        e.Handled=true;
        switch(e.Key)
        {
            case KeyCode.Left:case KeyCode.A:Previous(null,null!);break;
            case KeyCode.Right:case KeyCode.D:case KeyCode.Space:Following(null,null!);break;
            case KeyCode.Home:MoveTo(0);break;
            case KeyCode.End:MoveTo(photos.Count-1);break;
            case KeyCode.H:hidden=!hidden;UpdateControls();break;
            case KeyCode.T:ToggleFilm(null,null!);break;
            case KeyCode.G:Jump();break;
            case KeyCode.D1:Fit(null,null!);break;
            case KeyCode.OemPlus:case KeyCode.Add:Zoom(1.25);break;
            case KeyCode.OemMinus:case KeyCode.Subtract:Zoom(.8);break;
            case KeyCode.Enter:MoveTo(index);break;
            case KeyCode.C when Keyboard.Modifiers==(ModifierKeys.Control|ModifierKeys.Shift):Purge();break;
            default:e.Handled=false;break;
        }
    }
}

