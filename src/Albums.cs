using System.Windows.Controls;
using System.Windows.Threading;
namespace PhotoFlow;

public partial class Viewer
{
    // MTA workers serialize WPD calls. No heavy I/O runs on the UI thread.
    readonly SemaphoreSlim gate=new(1);
    async Task<T> OnDevice<T>(Func<T> callback,CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try{return await Task.Run(callback,ct);}finally{gate.Release();}
    }
    ISource? source;
    Item? root;
    readonly Dictionary<string,List<Item>> folders=[];
    readonly Stack<Item> crumbs=[];
    CancellationTokenSource session=new(), load=new(), browse=new();
    bool checking;
    async Task Watch()
    {
        if(source is not Usb phone||checking)return;
        checking=true;
        try
        {
            var ids=await Task.Run(Usb.Devices);
            if(source==phone && !ids.Any(x=>x.Id==phone.Id))
                Reset("手机已断开","已释放照片缓存。重新连接手机后可再次浏览。");
        }catch(Exception ex) when(ex is COMException or UnauthorizedAccessException)
        {
            if(source==phone)Reset("手机连接已中断","已清空缓存。请确认设备状态后重新连接。");
        }finally{checking=false;}
    }
    void Reset(string headline="连接手机，浏览相册",string hint="用 Type-C 数据线连接手机，解锁后选择「传输文件」。")
    {
        session.Cancel();session=new();
        load.Cancel();browse.Cancel(); HideSheet();
        var previous=source;source=null;root=null;folders.Clear();crumbs.Clear();
        if(previous!=null)_=OnDevice(()=>{previous.Dispose();return true;},CancellationToken.None);
        photos=[];index=-1;ClearPicture(); ShowNote("");
        Headline.Text=headline;Hint.Text=hint;
        Idle.Visibility=Visibility.Visible;ConnectButton.IsEnabled=true;
        Connection.Text="○   未连接"; Info.Text="仅在内存中浏览   /   只读"; Stats.Text="";
        Albums.Content="选择相册  ﹀";Albums.IsEnabled=false;
        reversed=false; UpdateControls();
    }
    void Connect(object? s,RoutedEventArgs e)=>_=OpenDevice(null,false);
    void TryDemo(object? s,RoutedEventArgs e)=>_=OpenDevice(null,true);
    async Task OpenDevice(Item? selected,bool demo)
    {
        Reset(demo?"正在准备演示相册":"正在连接手机","正在检查可用的相册目录…");
        ConnectButton.IsEnabled=false;
        var ct=session.Token;
        try
        {
            if(!demo && selected==null)
            {
                var all=await Task.Run(Usb.Devices,ct);ct.ThrowIfCancellationRequested();
                if(all.Count==0)throw new Notice("未发现 USB 手机。请确认数据线支持传输，手机已解锁并选择「传输文件」。");
                if(all.Count>1)
                {
                    Reset();Sheet("选择 USB 设备");
                    foreach(var entry in all)Row(entry.Name,()=>_=OpenDevice(entry,false));
                    return;
                }
                selected=all[0];
            }
            var opened=await OnDevice<ISource>(()=>demo?new Demo():new Usb(selected!),ct);
            if(ct.IsCancellationRequested){opened.Dispose();return;}
            source=opened;
            var storage=(await GetFolder(new("DEVICE","设备",true),ct)).Where(x=>x.Folder).ToList();
            ct.ThrowIfCancellationRequested();
            if(storage.Count==0)throw new Notice("手机尚未开放存储。请解锁屏幕并允许电脑访问文件，再重新连接。");
            root=storage.FirstOrDefault(f=>f.Name.Contains("内部")||f.Name.Contains("Internal",StringComparison.OrdinalIgnoreCase))??storage[0];
            Albums.IsEnabled=true;Connection.Text="●   "+source.Name;
            ConnectButton.IsEnabled=true;Idle.Visibility=Visibility.Collapsed;
            await Shortcut(false);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!ct.IsCancellationRequested) Reset("暂时无法连接",Explain(ex));}
    }
    string Explain(Exception ex)=>ex switch
    {
        Notice=>ex.Message,
        COMException {HResult:unchecked((int)0x80073D54)}=>"当前进程没有 Windows 所需的程序包标识（80073D54）。请在本机文件资源管理器中双击程序启动。",
        UnauthorizedAccessException=>"无法只读访问。请解锁手机，选择「传输文件」并允许访问。",
        COMException=>$"设备响应异常（{ex.HResult:X8}）。请检查 USB 连接、解锁状态和文件访问权限。",
        _=>"读取未完成，请检查连接后再试。"
    };
    async Task<List<Item>> GetFolder(Item folder,CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if(folders.TryGetValue(folder.Id,out var cached))return cached;
        var src=source!;
        var list=await OnDevice(()=>src.List(folder.Id,ct,n=>Dispatcher.BeginInvoke(new Action(()=>
        {
            if(!ct.IsCancellationRequested && index<0)ShowNote($"正在读取目录  ·  {n:N0} 项");
        }))),ct);
        ct.ThrowIfCancellationRequested();
        folders[folder.Id]=list;
        return list;
    }
    CancellationToken PrepareAlbum()
    {
        HideSheet();load.Cancel();browse.Cancel();
        browse=CancellationTokenSource.CreateLinkedTokenSource(session.Token);
        photos=[];index=-1;ClearPicture();UpdateControls();
        Info.Text="只读浏览";Stats.Text="";ShowNote("正在读取相册…");
        return browse.Token;
    }
    async Task Shortcut(bool shots)
    {
        if(root==null)return;
        var ct=PrepareAlbum();
        try
        {
            var top=await GetFolder(root,ct);
            foreach(string dir in shots?new[]{"Pictures","DCIM",""}:new[]{"DCIM","Pictures",""})
            {
                var parent=dir.Length==0?root:top.Find(x=>x.Folder && x.Name.Equals(dir,StringComparison.OrdinalIgnoreCase));
                if(parent==null)continue;
                var entries=await GetFolder(parent,ct);
                string[] names=shots?["screenshots","screenshot","截屏","屏幕截图"]:["camera","相机"];
                var found=entries.Find(x=>x.Folder && names.Contains(x.Name,StringComparer.OrdinalIgnoreCase));
                if(found==null)continue;
                var items=await GetFolder(found,ct);
                if(items.Any(x=>x.Photo)){Fill(found,items,shots?"截图":"相机");return;}
            }
            ShowNote(shots?"未找到截图，请从其他文件夹选择。":"未找到相机照片，请从其他文件夹选择。");
            Choose(null,null!);
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(!ct.IsCancellationRequested)ShowNote(Explain(ex));}
    }
    void Fill(Item folder,List<Item> files,string? label=null)
    {
        photos=files.Where(x=>x.Photo).OrderByDescending(x=>x.Date).ThenByDescending(x=>x.Name,StringComparer.OrdinalIgnoreCase).ToList();
        reversed=false;
        var name=label??folder.Name;
        Albums.Content=(name.Length>13?name[..12]+"…":name)+"  ﹀";
        if(photos.Count>0)MoveTo(0);
        else ShowNote("此文件夹中没有支持的照片。");
    }
    void Choose(object? s,RoutedEventArgs e)
    {
        if(root==null)return;
        Sheet("切换相册");
        Row("相机",()=>_=Shortcut(false));
        Row("截图",()=>_=Shortcut(true));
        Caption("其他相册  ·  按手机上的文件夹浏览");
        foreach(var storage in folders["DEVICE"].Where(x=>x.Folder))
            Row(storage.Name+"    ›",()=>{crumbs.Clear();_=Explore(storage);});
        Row("刷新目录",()=>{var storage=folders["DEVICE"];folders.Clear();folders["DEVICE"]=storage;_=Shortcut(false);});
    }
    int sheetId;
    async Task Explore(Item folder)
    {
        Sheet(folder.Name); int request=sheetId;
        var ct=session.Token;
        Row("‹    返回",()=>{if(crumbs.TryPop(out var prev))_=Explore(prev);else Choose(null,null!);});
        Caption("读取目录中…");
        try
        {
            var entries=await GetFolder(folder,ct);
            if(request!=sheetId)return;
            ShowNote(""); Rows.Children.RemoveAt(1);
            int count=entries.Count(x=>x.Photo);
            if(count>0)Row($"查看此相册   ·   {count:N0} 张",()=>{PrepareAlbum();Fill(folder,entries);});
            var dirs=entries.Where(d=>d.Folder).OrderBy(d=>d.Name).ToArray();
            if(dirs.Length==0 && count==0)Caption("此目录没有支持的照片或子文件夹。");
            foreach(var dir in dirs)Row(dir.Name+"    ›",()=>{crumbs.Push(folder);_=Explore(dir);});
        }
        catch(OperationCanceledException){}
        catch(Exception ex){if(request==sheetId)Caption(Explain(ex));}
    }
    void Sheet(string title)
    {
        sheetId++;PanelTitle.Text=title;Rows.Children.Clear();
        Shade.Visibility=Visibility.Visible;Scroller.ScrollToTop();
    }
    void HideSheet(){sheetId++;Shade.Visibility=Visibility.Collapsed;Rows.Children.Clear();}
    void CloseSheet(object? s,RoutedEventArgs e)=>HideSheet();
    void Caption(string text)=>Rows.Children.Add(new TextBlock{Text=text,TextWrapping=TextWrapping.Wrap,LineHeight=24,
        Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(5,9,4,8)});
    void Row(string text,Action click)
    {
        var b=new Button{Content=new TextBlock{Text=text,MaxWidth=318,TextTrimming=TextTrimming.CharacterEllipsis},
            Margin=new Thickness(0,3,4,3),Background=new SolidColorBrush(Color.FromRgb(47,54,63)),Padding=new Thickness(12,11,12,11)};
        b.Click+=(_,_)=>click();Rows.Children.Add(b);
    }
    void Options(object? s,RoutedEventArgs e)
    {
        Sheet("浏览设置");
        Caption("沿浏览方向预加载，反方向保留至多 5 张。缓存空间不足时自动减少。");
        Row($"预加载    {cache.Ahead} 张     ›",()=>{cache.Ahead=cache.Ahead switch{20=>30,30=>5,5=>10,_=>20};Restart();Options(s,e);});
        Row($"照片缓存预算    {cache.Limit} MB     ›",()=>{cache.Limit=cache.Limit switch{512=>1024,1024=>256,_=>512};Restart();Options(s,e);});
        Caption("← →  /  A D  翻页     空格  下一张     G  跳转\n滚轮  缩放     拖动  平移     1  原始大小\nF11  全屏     H  隐藏工具栏     T  缩略图\nHome / End  首尾     Esc  返回     Ctrl+Shift+C  清空");
        if(source!=null)
        {
            Row("清空内存缓存",()=>{HideSheet();Purge();});
            Row("断开并返回首页",()=>Reset());
        }
        Row("关闭",HideSheet);
    }
    void Jump()
    {
        if(index<0)return;
        Sheet($"跳转到照片  ·  1 – {photos.Count}");
        var input=new TextBox{Text=(index+1).ToString(),FontSize=18,Padding=new Thickness(8),Margin=new Thickness(0,5,4,12)};
        Rows.Children.Add(input);
        void Go(){if(int.TryParse(input.Text,out int n)&&n>=1&&n<=photos.Count){HideSheet();MoveTo(n-1);}else input.SelectAll();}
        input.KeyDown+=(_,e)=>{if(e.Key==System.Windows.Input.Key.Enter)Go();};
        Row("跳转",Go);input.Focus();input.SelectAll();
    }
}

