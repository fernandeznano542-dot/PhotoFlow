// Only the read surface of the WPD COM contracts is exposed. Unused slots
// keep the exact order of the Windows SDK PortableDeviceApi/Types interfaces.
using System.Runtime.InteropServices.ComTypes;
namespace PhotoFlow;

[StructLayout(LayoutKind.Sequential,Pack=4)]
internal readonly struct Key(string guid, uint number)
{
    public readonly Guid Format = new(guid);
    public readonly uint Number = number;
}
[StructLayout(LayoutKind.Explicit, Size=24)]
struct Value
{
    [FieldOffset(0)] public ushort Type;
    [FieldOffset(8)] public double Days;
    [FieldOffset(8)] public long Time;
}
[ComImport, Guid("a1567595-4c2f-4574-a6fa-ecef917b9a40"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IManager
{
    void GetDevices(IntPtr buffer,ref uint count);
    void RefreshDeviceList();
    void FriendlyName([MarshalAs(UnmanagedType.LPWStr)]string id,IntPtr buffer,ref uint count);
}
[ComImport, Guid("625e2df8-6392-4cf0-9ad1-3cfa5f17775c"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IDevice
{
    void Open([MarshalAs(UnmanagedType.LPWStr)]string id,IValues client);
    void Reserved4();
    void Content(out IContent content);
    void Reserved6();
    void Cancel();
    void Close();
}
[ComImport, Guid("6a96ed84-7c73-4480-9938-bf5af477d426"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IContent
{
    void EnumObjects(uint flags,[MarshalAs(UnmanagedType.LPWStr)]string parent,IntPtr filter,out IIds ids);
    void Properties(out IProperties props);
    void Transfer(out IResources resources);
}
[ComImport, Guid("10ece955-cf41-4728-bfa0-41eedf1bbf19"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IIds
{
    [PreserveSig] int Next(uint count,IntPtr buffer,out uint fetched);
}
[ComImport, Guid("7f6d695c-03df-4439-a809-59266beee3a6"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IProperties
{
    void Reserved3(); void Reserved4();
    void GetValues([MarshalAs(UnmanagedType.LPWStr)]string id,IKeys keys,out IValues values);
}
[ComImport, Guid("fd8878ac-d841-4d17-891c-e6829cdb6934"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IResources
{
    void Reserved3(); void Reserved4();
    void GetStream([MarshalAs(UnmanagedType.LPWStr)]string id,in Key resource,uint access, ref uint suggested, out IStream stream);
}
[ComImport, Guid("dada2357-e0ad-492e-98db-dd61c53ba353"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IKeys
{
    void Reserved3(); void Reserved4();
    void Add(in Key key);
}
[ComImport, Guid("6848f6f2-3155-4f86-b6f5-263eeeab3143"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IValues
{
    void Reserved3();void Reserved4();void Reserved5();
    [PreserveSig] int Get(in Key key,out Value value);
    void SetString(in Key key,[MarshalAs(UnmanagedType.LPWStr)]string data);
    [PreserveSig] int GetString(in Key key,[MarshalAs(UnmanagedType.LPWStr)]out string? data);
    void SetUInt(in Key key,uint data);
    [PreserveSig] int GetUInt(in Key key,out uint data);
    void Reserved11();void Reserved12();void Reserved13();
    [PreserveSig] int GetSize(in Key key,out ulong size);
    void Reserved15();void Reserved16();void Reserved17();void Reserved18();
    void Reserved19();void Reserved20();void Reserved21();void Reserved22();
    void Reserved23();void Reserved24();void Reserved25();void Reserved26();void Reserved27();
    [PreserveSig] int GetGuid(in Key key,out Guid value);
}
