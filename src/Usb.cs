namespace PhotoFlow;

sealed class Usb : ISource
{
    const string Client = "204D9F0C-2292-4080-9F42-40664E70F859";
    const string Obj = "EF6B490D-5CD8-437A-AFFC-DA8B60EE4A3C";
    static readonly Key Resource = new("E81E79BE-34F0-41BF-B53F-F1A06AE87842",0);
    static readonly Guid Folder = new("27e2e392-a111-48e0-ab0c-e17705a05f85");
    static readonly Guid Functional = new("99ed0160-17ff-4c44-9d98-1d7a6f941921");
    [DllImport("ole32.dll")] static extern int PropVariantClear(ref Value v);
    static T New<T>(string id) => (T)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid(id),true)!)!;
    static void Free(object? rcw) {if(rcw!=null) Marshal.ReleaseComObject(rcw);}
    static IValues ClientInfo()
    {
        var v=New<IValues>("0c15d503-d017-47ce-9016-7b3f978721cc");
        v.SetString(new(Client,2),"PhotoFlow");
        v.SetUInt(new(Client,3),1);
        v.SetUInt(new(Client,4),0);
        v.SetUInt(new(Client,5),0);
        v.SetUInt(new(Client,9),0x80000000); // GENERIC_READ; never retry with write access.
        if(v.GetUInt(new(Client,9),out uint rights)!=0 || rights!=0x80000000)
            throw new Notice("无法确认只读权限，已停止连接。");
        return v;
    }
    public static void CheckBindings()
    {
        var info=ClientInfo();
        try
        {
            info.GetString(new(Client,2),out string? name);
            if(name!="PhotoFlow") throw new Exception("WPD client values");
            var keys=New<IKeys>("de2d022d-2480-43be-97f0-d1fa2cf98f4f");
            keys.Add(new(Obj,12)); Free(keys);
            Free(New<IDevice>("f7c0039a-4762-488a-b4b3-760ef9a1ba9b"));
            _=Devices();
        } finally {Free(info);}
    }
    // Both WPD enumerators return CoTaskMem-allocated strings.
    static string[] Strings(uint n,Func<IntPtr,uint> fill)
    {
        if(n==0)return [];
        var ptrs=new IntPtr[checked((int)n)];
        var handle=GCHandle.Alloc(ptrs,GCHandleType.Pinned);
        try
        {
            var count=Math.Min(n,fill(handle.AddrOfPinnedObject()));
            return ptrs.Take((int)count).Select(p=>Marshal.PtrToStringUni(p)??"").ToArray();
        }
        finally {handle.Free(); foreach(var p in ptrs) if(p!=0)Marshal.FreeCoTaskMem(p);}
    }
    public static List<Item> Devices()
    {
        var m=New<IManager>("0af10cec-2ecd-4b92-9581-34f6ae0637f3");
        try
        {
            m.RefreshDeviceList();
            uint n=0;m.GetDevices(0,ref n);
            List<Item> result=[];
            foreach(var id in Strings(n,p=>{uint max=n; m.GetDevices(p,ref max);return max;}))
            {
                if(!id.Contains(@"usb#",StringComparison.OrdinalIgnoreCase)
                   && !id.Contains(@"usb\",StringComparison.OrdinalIgnoreCase))continue;
                string name="USB 手机";
                IntPtr buf=Marshal.AllocCoTaskMem(2048);
                try {uint len=1024;m.FriendlyName(id,buf,ref len);if(len>1)name=Marshal.PtrToStringUni(buf)??name;}
                catch(COMException){} finally{Marshal.FreeCoTaskMem(buf);}
                result.Add(new(id,name));
            }
            return result;
        }
        finally{Free(m);}
    }

    readonly IDevice device;
    readonly IContent content=null!;
    readonly IProperties props=null!;
    readonly IResources resources=null!;
    readonly IKeys wanted=null!;
    public string Name {get;}
    public string Id {get;}
    public Usb(Item phone)
    {
        Name=phone.Name;Id=phone.Id;
        device=New<IDevice>("f7c0039a-4762-488a-b4b3-760ef9a1ba9b");
        try
        {
            var client=ClientInfo();
            try {device.Open(Id,client);} finally{Free(client);}
            device.Content(out content);
            content.Properties(out props);content.Transfer(out resources);
            wanted=New<IKeys>("de2d022d-2480-43be-97f0-d1fa2cf98f4f");
            foreach(uint key in new uint[]{4,7,11,12,18,19})wanted.Add(new(Obj,key));
        } catch {Dispose();throw;}
    }
    static DateTime Date(IValues v,uint number)
    {
        if(v.Get(new(Obj,number),out var pv)<0)return default;
        try {return pv.Type switch {7=>DateTime.FromOADate(pv.Days),64=>DateTime.FromFileTime(pv.Time),_=>default};}
        catch(ArgumentException){return default;} finally{PropVariantClear(ref pv);}
    }
    public List<Item> List(string parent,CancellationToken stop,Action<int>? progress=null)
    {
        List<Item> items=[];
        content.EnumObjects(0,parent,0,out var ids);
        int skipped=0;
        try
        {
            while(true)
            {
                stop.ThrowIfCancellationRequested();
                var batch=Strings(64,p=>{int hr=ids.Next(64,p,out var read);if(hr<0)Marshal.ThrowExceptionForHR(hr);return read;});
                if(batch.Length==0)break;
                foreach(string id in batch)
                {
                    stop.ThrowIfCancellationRequested();
                    try
                    {
                        props.GetValues(id,wanted,out var v);
                        try
                        {
                            v.GetGuid(new(Obj,7),out var type);
                            v.GetString(new(Obj,12),out var name);
                            if(string.IsNullOrWhiteSpace(name))v.GetString(new(Obj,4),out name);
                            bool directory=type==Folder || type==Functional || parent=="DEVICE";
                            if(string.IsNullOrEmpty(name)){if(directory)name="存储设备";else continue;}
                            v.GetSize(new(Obj,11),out var bytes);
                            var date=Date(v,18); if(date==default)date=Date(v,19);
                            var entry=new Item(id,name,directory,(long)bytes,date);
                            if(directory||entry.Photo) items.Add(entry);
                        }finally{Free(v);}
                    }
                    catch(COMException) when(++skipped<12) { }
                }
                progress?.Invoke(items.Count);
            }
            return items;
        }finally{Free(ids);}
    }
    public byte[] Read(Item file,CancellationToken stop)
    {
        const int max=128*1024*1024;
        if(file.Bytes>max)throw new Notice("单张原图超过 128 MB，已跳过。");
        uint size=0;
        resources.GetStream(file.Id, Resource,0,ref size,out var stream); // STGM_READ
        IntPtr received=Marshal.AllocCoTaskMem(sizeof(int));
        try
        {
            byte[] buffer=new byte[Math.Clamp(size,65536u,1048576u)];
            using var dst=new MemoryStream((int)Math.Max(file.Bytes,0));
            while(true)
            {
                stop.ThrowIfCancellationRequested();
                stream.Read(buffer,buffer.Length,received);
                int read=Marshal.ReadInt32(received);
                if(read==0)break;
                if(dst.Length+read>max)throw new Notice("照片过大，已停止读取。");
                dst.Write(buffer,0,read);
            }
            if(dst.Length==0 || (file.Bytes>0 && dst.Length<file.Bytes))throw new IOException();
            return dst.Length==dst.Capacity ? dst.GetBuffer() : dst.ToArray();
        } finally {Marshal.FreeCoTaskMem(received);Free(stream);}
    }
    public void Dispose()
    {
        Free(wanted); Free(resources); Free(props); Free(content);
        try {device.Close();}catch(COMException){}
        Free(device);
    }
}
