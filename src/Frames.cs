namespace PhotoFlow;

sealed class Frame(byte[] raw)
{
    public byte[] Raw {get;}=raw;
    public BitmapSource? Thumb,Screen,Original;
    public int Width,Height;
    public bool Failed;
    public static long Size(BitmapSource? b)=> b==null ? 0L : (long)b.PixelWidth*b.PixelHeight*4;
    public long Cost=>Raw.LongLength+Size(Thumb)+Size(Screen)+Size(Original);

    public (BitmapSource Photo,int W,int H) Decode(int edge)
    {
        using var stream=new MemoryStream(Raw,false);
        var decoder=BitmapDecoder.Create(stream,BitmapCreateOptions.PreservePixelFormat|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
        var f=decoder.Frames[0];
        int w=f.PixelWidth,h=f.PixelHeight;
        if((long)w*h>150_000_000 || w<=0 || h<=0)throw new Notice("照片分辨率过高，已跳过。");
        int orient=1;
        try
        {
            if(f.Metadata is BitmapMetadata md)
                orient=Convert.ToInt32(md.GetQuery("/app1/ifd/{ushort=274}")??md.GetQuery("/ifd/{ushort=274}")??1);
        }catch(Exception ex) when(ex is not OutOfMemoryException){}
        stream.Position=0;
        var img=new BitmapImage();
        img.BeginInit();
        img.CacheOption=BitmapCacheOption.OnLoad;
        img.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
        img.StreamSource=stream;
        if(edge>0 && Math.Max(w,h)>edge)
        {
            if(w>=h)img.DecodePixelWidth=edge;else img.DecodePixelHeight=edge;
        }
        img.EndInit(); img.Freeze();
        BitmapSource output=img;
        if(orient is >=2 and <=8)
        {
            var g=new TransformGroup();
            if(orient is 2 or 4 or 5 or 7)g.Children.Add(new ScaleTransform(-1,1));
            int rot=orient switch{3 or 4=>180,5 or 8=>270,6 or 7=>90,_=>0};
            if(rot!=0)g.Children.Add(new RotateTransform(rot));
            g.Freeze();
            output=new TransformedBitmap(img,g);output.Freeze();
            if(orient>=5)(w,h)=(h,w);
        }
        return (output,w,h);
    }
}

sealed class BufferSet
{
    readonly Dictionary<int,Frame> entries=[];
    public int Ahead=20;
    public int Limit=512;
    public int Count=>entries.Values.Count(f=>!f.Failed);
    public long Memory=>entries.Values.Sum(f=>f.Cost);
    public long Budget=>Limit*1024L*1024;
    public Frame? this[int i]=>entries.GetValueOrDefault(i);
    public void Clear()=>entries.Clear();
    public void Put(int i,Frame frame)=>entries[i]=frame;
    public void Remove(int i)=>entries.Remove(i);
    public IEnumerable<int> Plan(int center,int direction,int total)
    {
        if(center<0||center>=total)yield break;
        yield return center;
        int back=Math.Min(5,Ahead);
        for(int d=1;d<=Ahead;d++)
        {
            int next=center+direction*d,prev=center-direction*d;
            if(next>=0&&next<total)yield return next;
            if(d<=back&&prev>=0&&prev<total)yield return prev;
        }
    }
    public void Trim(int[] order,long extra=0)
    {
        int current=order[0];
        foreach(int i in entries.Keys.ToArray())
        {
            if(!order.Contains(i)){entries.Remove(i);continue;}
            if(i!=current)entries[i].Original=null;
            if(Math.Abs(i-current)>2)entries[i].Screen=null;
        }
        long cost=Memory+extra;
        for(int pos=order.Length-1;pos>0 && cost>Budget;pos--)
            if(entries.Remove(order[pos],out var f))cost-=f.Cost;
    }
}

// Deterministic in-memory landscape generator, no photo files or network.
sealed class Demo : ISource
{
    public string Name=>"演示相册";
    public List<Item> List(string parent,CancellationToken stop,Action<int>? progress=null)
    {
        stop.ThrowIfCancellationRequested();
        return parent switch
        {
            "DEVICE"=>[new("root","内部存储",true)],
            "root"=>[new("dcim","DCIM",true),new("pic","Pictures",true)],
            "dcim"=>[new("cam","Camera",true)],
            "pic"=>[new("shot","Screenshots",true),new("other","山与海",true)],
            _=>Enumerable.Range(0,parent=="cam"?96:32).Select(i=>new Item(parent+i,$"风景 {i+1:000}.jpg",false,0,DateTime.Today.AddDays(-i))).ToList()
        };
    }
    public byte[] Read(Item file,CancellationToken stop)
    {
        int n=int.Parse(new string(file.Id.Where(char.IsDigit).ToArray()));
        bool tall=file.Id.StartsWith("shot") || n%6==4;
        if(file.Id.StartsWith("other"))n+=3;
        int w=tall?720:1440,h=tall?1200:900;
        int[] palette=(n%6) switch
        {
            0=>[0x375C85,0xefa08d,0xffdcaa,0x966b83,0x594f70,0x2b3956,0x162736],
            1=>[0x166884,0x69c1c5,0xffebc4,0x5696a0,0x28687d,0x154457,0x0a2a3c],
            2=>[0x372d66,0xb174ab,0xffab98,0x79548b,0x523f76,0x392f5c,0x211c41],
            3=>[0x957f75,0xfac17e,0xffedc2,0xcc804e,0xa65237,0x763d38,0x452f30],
            4=>[0x343e5d,0x7399b4,0xb5e8df,0x54788f,0x3b546e,0x243551,0x141f39],
            _=>[0x518993,0xc8d0ab,0xfff1c1,0x80a58e,0x497970,0x275553,0x132f39]
        };
        static int Mix(int a,int b,double p)
        {
            p=Math.Clamp(p,0,1);
            int ch(int shift)=> (int)(((a>>shift)&255)*(1-p)+((b>>shift)&255)*p);
            return (ch(16)<<16)|(ch(8)<<8)|ch(0);
        }
        var rnd=new Random(n+302);
        var pixels=new int[w*h];
        double sx=(.26+.5*rnd.NextDouble())*w,sy=(.27+.13*rnd.NextDouble())*h,r=Math.Min(w,h)*.093;
        double[,] ridge=new double[4,w];
        for(int layer=0;layer<4;layer++)
        {
            double phi=rnd.NextDouble()*8;
            for(int x=0;x<w;x++)
            {
                double u=(double)x/w,s=.46+.12*layer;
                for(int j=0;j<8;j++)s+=.079*Math.Pow(.55,j)*Math.Sin((6+layer)*Math.Pow(2.17,j)*u+phi*(j+1));
                ridge[layer,x]=s*h;
            }
        }
        for(int y=0;y<h;y++)
        {
            if(y%64==0)stop.ThrowIfCancellationRequested();
            double t=(double)y/h;
            int sky=t<.34 ? Mix(palette[0],palette[1],t/.34) : Mix(palette[1],palette[2],(t-.34)/.16);
            int[] slopes=Enumerable.Range(0,4).Select(i=>Mix(palette[i+3],palette[2],Math.Max(0,t-.48-i*.12)*.85)).ToArray();
            for(int x=0;x<w;x++)
            {
                int color=(x-sx)*(x-sx)+(y-sy)*(y-sy)<r*r ? 0xfff3cc : sky;
                for(int k=3;k>=0;k--)if(y>=ridge[k,x]){color=slopes[k];break;}
                if(t>.82 && n%2==0)
                {
                    int yy=(int)(1.64*h)-y;
                    int xx=Math.Clamp(x+(int)((t-.82)*rnd.Next(-120,121)),0,w-1);
                    color=Mix(pixels[yy*w+xx],palette[4],.42);
                    if(Math.Abs(x-sx)<rnd.NextDouble()*r && rnd.NextDouble()<.06)color=palette[2];
                }
                pixels[y*w+x]=color-rnd.Next(0,4)*0x010101;
            }
        }
        var bitmap=BitmapSource.Create(w,h,96,96,PixelFormats.Bgr32,null,pixels,w*4);
        var jpg=new JpegBitmapEncoder{QualityLevel=90};
        jpg.Frames.Add(BitmapFrame.Create(bitmap));
        using var ms=new MemoryStream();jpg.Save(ms);return ms.ToArray();
    }
    public void Dispose(){}
}

