using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using Microsoft.Win32;

internal static class MicDevices
{
    [DllImport("bthprops.cpl")]
    private static extern nint BluetoothFindFirstRadio(ref int size, out nint radio);
    [DllImport("bthprops.cpl")]
    private static extern bool BluetoothFindRadioClose(nint find);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)]
    private static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] buffer, int length, int flags);

    private static bool Radio()
    {
        int size = 4;
        try
        {
            var find = BluetoothFindFirstRadio(ref size, out var radio);
            if (find == 0) return false;
            CloseHandle(radio);
            BluetoothFindRadioClose(find);
            return true;
        }
        catch (DllNotFoundException) { return false; }
    }

    private static bool PortableUsb()
    {
        var ids = new char[32768];
        return CM_Get_Device_ID_ListW("{eec5ad98-8080-425f-922a-dabf3de3f69a}", ids, ids.Length, 0x300) == 0
            && new string(ids).Split('\0').Any(id => id.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase));
    }

    internal static string Kind(NetworkInterface nic)
    {
        string info = nic.Name + " " + nic.Description;
        try
        {
            const string system = @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\";
            var path = system + @"Control\Network\{4D36E972-E325-11CE-BFC1-08002BE10318}\" + nic.Id + @"\Connection";
            if (Registry.GetValue(path, "PnpInstanceID", null) is string id)
                info += " " + Registry.GetValue(system + @"Enum\" + id, "Service", null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Security.SecurityException) { }
        bool Has(string word) => info.Contains(word, StringComparison.OrdinalIgnoreCase);
        if (Has("Bluetooth") || Has("蓝牙") || Has("BthPan")) return "bt";
        if (Has("RNDIS") || Has("Remote NDIS") || Has("Apple Mobile") || Has("USB NCM") ||
            Has("UsbNcm") || Has("USB Ethernet/RNDIS") || Has("网络共享") || Has("Tethering")) return "usb";
        return "wifi";
    }

    internal static string Hint(string mode)
    {
        if (mode == "wifi") return "请让手机与电脑接入同一可信局域网，电脑也可以使用网线。";
        var cards = NetworkInterface.GetAllNetworkInterfaces().Where(n => Kind(n) == mode).ToArray();
        if (cards.Any(n => n.OperationalStatus == OperationalStatus.Up))
            return "共享网卡已连接，尚无可用的内网 IPv4 地址。请检查自动获取 IP 设置。";
        if (mode == "bt")
            return (Radio() ? "已检测到蓝牙。" : "未检测到可用蓝牙适配器，请检查开关及驱动。\n") +
                (cards.Length > 0 ? "PAN 尚未连接。" : "未发现 PAN 网卡。") +
                "\n手机开启蓝牙网络共享，电脑配对后加入个人区域网（PAN）。";
        return (cards.Length > 0 ? "USB 共享网卡已安装，尚未连接。" :
            PortableUsb() ? "已检测到 USB 便携设备，尚未发现共享网卡。" : "未发现共享网卡，请使用数据线连接手机并解锁。") +
            "\n在手机的个人热点设置中开启 USB 网络共享，仅文件传输无法配对。";
    }
}
