using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Windows.Foundation;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace InkCompanion;

// A small .NET Framework process uses Windows' built-in WinRT projection.
// stdin carries only two packed image planes. No pairing, pin or firmware changes.
internal static class Program
{
    private static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            if (args.Length == 1 && args[0] == "--self-test")
            {
                byte[] bytes = { 0x30, 0x0f, 0x81 };
                if (!Bytes(BufferOf(bytes)).SequenceEqual(bytes)) throw new InvalidDataException();
                var watcher = new BluetoothLEAdvertisementWatcher();
                Console.WriteLine("WinRT OK / watcher: " + watcher.Status);
                return 0;
            }
            if (args.Length != 1 && args.Length != 2) throw new Exception("缺少屏幕 ID");
            var id = args[0].ToUpperInvariant();
            if (!Protocol.Matches("EPD_" + id, id)) throw new Exception("ID 必须是 4 位十六进制数");
            byte[] frame = null;
            if (args.Length == 2)
            {
                using var input = Console.OpenStandardInput();
                using var mem = new MemoryStream();
                await input.CopyToAsync(mem);
                frame = mem.ToArray();
                if (frame.Length != 2 * Protocol.Plane) throw new Exception("画面长度错误");
            }
            await Run(id, frame, args.Last());
            return 0;
        }
        catch (Exception e) { Console.WriteLine("ERROR " + e.Message); return 1; }
    }

    private static async Task<ulong> Scan(string id)
    {
        var seen = new TaskCompletionSource<ulong>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, adv) => {
            if (Protocol.Matches(adv.Advertisement.LocalName, id)) seen.TrySetResult(adv.BluetoothAddress);
        };
        watcher.Stopped += (_, e) => seen.TrySetException(new IOException("蓝牙扫描停止：" + e.Error));
        watcher.Start();
        try
        {
            if (await Task.WhenAny(seen.Task, Task.Delay(16000)) != seen.Task)
                throw new TimeoutException("未发现 EPD_" + id + " 或 NRF_EPD_" + id + "。请关闭网页连接，检查蓝牙和设备 ID。");
            return await seen.Task;
        }
        finally { watcher.Stop(); }
    }

    private static Task<T> Win<T>(IAsyncOperation<T> op)
    {
        var source = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        op.Completed = (done, status) => {
            try { source.TrySetResult(done.GetResults()); }
            catch (Exception e) { source.TrySetException(e); }
            finally { done.Close(); }
        };
        return source.Task;
    }

    private static byte[] Bytes(IBuffer buf)
    {
        using var reader = DataReader.FromBuffer(buf);
        var data = new byte[buf.Length];
        reader.ReadBytes(data);
        return data;
    }

    private static IBuffer BufferOf(byte[] data)
    {
        using var writer = new DataWriter();
        writer.WriteBytes(data);
        return writer.DetachBuffer();
    }

    private static void Check(GattCommunicationStatus s)
    {
        if (s != GattCommunicationStatus.Success) throw new IOException("蓝牙操作失败：" + s);
    }

    private static async Task<GattCharacteristic> Find(GattDeviceService service, string uuid)
    {
        var c = await Win(service.GetCharacteristicsForUuidAsync(Guid.Parse(uuid), BluetoothCacheMode.Uncached));
        Check(c.Status);
        return c.Characteristics.Single();
    }

    private static async Task Run(string id, byte[] frame, string expected)
    {
        Console.WriteLine("扫描设备 " + id);
        var address = await Scan(id);
        using var device = await Win(BluetoothLEDevice.FromBluetoothAddressAsync(address));
        if (device == null) throw new IOException("无法打开蓝牙设备");
        var result = await Win(device.GetGattServicesForUuidAsync(Guid.Parse(Protocol.Service), BluetoothCacheMode.Uncached));
        Check(result.Status);
        using var service = result.Services.Single();
        var rx = await Find(service, Protocol.Rx);
        var tx = await Find(service, Protocol.Tx);
        var version = await Win(tx.ReadValueAsync(BluetoothCacheMode.Uncached));
        Check(version.Status);
        var fw = Bytes(version.Value).First();
        if (fw < 0x16) throw new IOException("固件早于 0x16，请使用原网页");
        var config = new TaskCompletionSource<byte>(TaskCreationOptions.RunContinuationsAsynchronously);
        int reported = 20;
        rx.ValueChanged += (_, change) => {
            byte[] data = Bytes(change.CharacteristicValue);
            string text = Encoding.ASCII.GetString(data);
            if (text.StartsWith("mtu="))
            {
                if (int.TryParse(text.Substring(4), out var n) && n >= 20)
                    System.Threading.Interlocked.Exchange(ref reported, Math.Min(244, n));
            }
            else if (!text.StartsWith("t=") && data.Length >= 8) config.TrySetResult(data[7]);
        };
        Check(await Win(rx.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify)));
        async Task Write(byte[] buffer)
        {
            Check(await Win(rx.WriteValueAsync(BufferOf(buffer), GattWriteOption.WriteWithResponse)));
            await Task.Delay(50);
        }

        await Write(new byte[]{1});
        if (await Task.WhenAny(config.Task, Task.Delay(5000)) != config.Task) throw new IOException("未收到屏幕配置，已停止");
        var driver = await config.Task;
        if (driver == 8 || driver == 9 || driver == 255) throw new IOException("不支持此驱动，请用原网页传图");
        var binding = $"{address:X12}-{fw:X2}-{driver:X2}";
        Console.WriteLine("DEVICE " + binding);
        if (frame == null) return;
        if (binding != expected) throw new IOException("地址、固件或驱动改变，请重新绑定");
        await Task.Delay(350);
        int limit = Math.Min(Math.Max(20, (int)service.Session.MaxPduSize - 3), reported);
        int sent = 0, prev = -1;
        foreach (var packet in Protocol.Packets(frame, limit))
        {
            await Write(packet);
            sent += packet.Length - 2;
            var part = 10 * sent / frame.Length;
            if (part != prev) { Console.WriteLine("传输进度 " + part * 10 + "%"); prev = part; }
        }
        await Write(new byte[]{5});
        Console.WriteLine("REFRESH");
    }
}
