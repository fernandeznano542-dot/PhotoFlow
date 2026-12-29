using PhotoFlow;
var stage="binding";
try
{
    Usb.CheckBindings(); Console.WriteLine("COM read rights OK");
    stage="discovery";
    var devices=Usb.Devices();
    Console.WriteLine($"USB devices: {devices.Count}");
    if(!args.Contains("--usb"))return 0;
    var phone=devices.Single(x=>x.Id.Contains("vid_339b",StringComparison.OrdinalIgnoreCase));
    stage="open";
    using var usb=new Usb(phone);
    stage="storage";
    var storage=usb.List("DEVICE",default);
    Console.WriteLine("storage count="+storage.Count);
    foreach(var root in storage.Where(x=>x.Folder).Take(1))
    {
        stage="root";
        var entries=usb.List(root.Id,default);
        Console.WriteLine("storage folders="+entries.Count(x=>x.Folder));
        foreach(var dir in entries.Where(x=>x.Folder && (x.Name=="DCIM" || x.Name=="Pictures")))
        {
            stage="albums";
            var albums=usb.List(dir.Id,default);
            Console.WriteLine(dir.Name+": "+albums.Count(x=>x.Folder)+" folders");
            foreach(var album in albums.Where(x=>x.Folder && (x.Name=="Camera" || x.Name=="Screenshots")))
            {
                stage="list";
                var watch=Stopwatch.StartNew();
                var files=usb.List(album.Id,default).Where(x=>x.Photo).OrderByDescending(x=>x.Date).ToList();
                Console.WriteLine($"{album.Name}: {files.Count} photos, {files.Count(x=>x.Date!=default)} dated in {watch.ElapsedMilliseconds}ms");
                if(album.Name!="Camera"||!args.Contains("--sample"))continue;
                foreach(var f in files.Where(x=>x.Name.EndsWith(".jpg",StringComparison.OrdinalIgnoreCase)).Take(3))
                {
                    stage="read";
                    watch.Restart();var frame=new Frame(usb.Read(f,default));var read=watch.ElapsedMilliseconds;
                    stage="decode";watch.Restart();var result=frame.Decode(1920);
                    if(result.W<1)throw new Exception();
                    Console.WriteLine($"read {frame.Raw.Length/1048576.0:F1} MiB in {read}ms, decode {watch.ElapsedMilliseconds}ms");
                }
            }
        }
    }
    return 0;
}
catch(Exception ex){Console.WriteLine($"{stage}: {ex.GetType().Name} {ex.HResult:X8}");return 1;}
