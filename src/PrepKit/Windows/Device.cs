using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Foundation;

namespace PrepKit;

/// <summary>A device as Windows' Device Manager knows it.</summary>
readonly record struct Device(uint Node, string Id)
{
    public static unsafe List<string> Interfaces(in Guid kind, string? device = null)
    {
        fixed (char* id = device)
            while (true)
            {
                Check(PInvoke.CM_Get_Device_Interface_List_Size(out var size, kind, id, CM_GET_DEVICE_INTERFACE_LIST_FLAGS.CM_GET_DEVICE_INTERFACE_LIST_PRESENT));
                var list = new char[size];
                CONFIGRET result;
                fixed (char* room = list) result = PInvoke.CM_Get_Device_Interface_List(kind, id, room, size, CM_GET_DEVICE_INTERFACE_LIST_FLAGS.CM_GET_DEVICE_INTERFACE_LIST_PRESENT);
                if (result == CONFIGRET.CR_BUFFER_SMALL) continue;   // something was plugged in just now
                Check(result);
                return [.. new string(list).Split('\0', StringSplitOptions.RemoveEmptyEntries)];
            }
    }

    static void Check(CONFIGRET result)
    {
        if (result != CONFIGRET.CR_SUCCESS) throw new PrepException(PrepError.Failed, log: $"Windows didn’t list the devices: {result}");
    }

    public static Device? Of(string interfacePath)
    {
        var value = new byte[1024];
        var size = (uint)value.Length;
        return PInvoke.CM_Get_Device_Interface_Property(interfacePath, PInvoke.DEVPKEY_Device_InstanceId, out _, value, ref size, 0) == CONFIGRET.CR_SUCCESS
            ? Named(Words(value.AsSpan(0, (int)size))) : null;
    }

    public static unsafe Device? Named(string id)
    {
        fixed (char* name = id)
            return PInvoke.CM_Locate_DevNode(out var node, name, CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_NORMAL) == CONFIGRET.CR_SUCCESS ? new Device(node, id) : null;
    }

    /// <summary>This device, the one it is plugged into, and so on.</summary>
    public IEnumerable<Device> WithParents()
    {
        var at = this;
        for (var depth = 0; depth < 32; depth++)
        {
            yield return at;
            if (PInvoke.CM_Get_Parent(out var parent, at.Node, 0) != CONFIGRET.CR_SUCCESS) yield break;
            var up = new Device(parent, "");
            at = up with { Id = up.Text(PInvoke.DEVPKEY_Device_InstanceId) ?? "" };
        }
    }

    public string? Text(in DEVPROPKEY key) => Value(key) is { } value ? Words(value) : null;
    public uint? Number(in DEVPROPKEY key) => Value(key) is { Length: >= 4 } value ? BitConverter.ToUInt32(value) : null;
    public bool? Flag(in DEVPROPKEY key) => Value(key) is { Length: >= 1 } value ? value[0] != 0 : null;

    byte[]? Value(in DEVPROPKEY key)
    {
        var value = new byte[1024];
        var size = (uint)value.Length;
        return PInvoke.CM_Get_DevNode_Property(Node, key, out _, value, ref size, 0) == CONFIGRET.CR_SUCCESS ? value[..(int)size] : null;
    }

    static string Words(ReadOnlySpan<byte> value) => Native.Text(MemoryMarshal.Cast<byte, char>(value));
}
