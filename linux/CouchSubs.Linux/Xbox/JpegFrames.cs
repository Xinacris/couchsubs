// SPDX-License-Identifier: AGPL-3.0-only

using System.Runtime.InteropServices;
using CouchSubs.Core;
using CouchSubs.Shell;

namespace CouchSubs.Linux.Xbox;

/// <summary>
/// Oynatıcının JPEG karesi → BGRA <see cref="Frame"/>. Windows WPF'in JpegBitmapDecoder'ını kullanır; Linux'ta yeni bağımlılık
/// eklenmez: Tesseract'ın zaten getirdiği Leptonica (libjpeg ile) çözer. Kütüphane bulunamazsa <see cref="Available"/> false.
/// </summary>
public static unsafe class JpegFrames
{
    // Tesseract'ın DllImport çözücüsü bu derlemeye bağlı (TesseractReader); ikinci bir çözücü kurulamaz, işlevler elle alınır.
    private static readonly Lazy<Api?> Lib = new(Load);

    public static bool Available => Lib.Value is not null;

    /// <summary>data URL (<c>data:image/jpeg;base64,...</c>) ya da düz base64 → JPEG baytları; çözülemezse null.</summary>
    public static byte[]? FromDataUrl(string? dataUrl)
    {
        if (string.IsNullOrEmpty(dataUrl)) return null;
        var comma = dataUrl.IndexOf(',');
        try { return Convert.FromBase64String(comma >= 0 ? dataUrl[(comma + 1)..] : dataUrl); }
        catch (FormatException) { return null; }
    }

    /// <summary>JPEG'i çözer; <paramref name="stream"/> akışın boyutu (tanı satırı, #1385). Çözülemezse null.</summary>
    public static Frame? Decode(byte[] jpeg, string stream)
    {
        if (Lib.Value is not { } api || jpeg.Length == 0) return null;
        nint pix, converted = 0;
        fixed (byte* data = jpeg) pix = api.ReadMem(data, (nuint)jpeg.Length);
        if (pix == 0) return null;
        try
        {
            converted = api.ConvertTo32(pix);
            if (converted == 0) return null;
            var width = api.GetWidth(converted);
            var height = api.GetHeight(converted);
            var wpl = api.GetWpl(converted);
            var words = (uint*)api.GetData(converted);
            if (width <= 0 || height <= 0 || words == null) return null;
            var stride = width * 4;
            var pixels = new byte[stride * height];
            fixed (byte* output = pixels)
            {
                for (var y = 0; y < height; y++)
                {
                    var row = words + (long)y * wpl;
                    var target = output + (long)y * stride;
                    for (var x = 0; x < width; x++)
                    {
                        // Leptonica'nın 32 bitlik pikseli sözcük olarak RGBA'dır (R en üst baytta); BGRA'ya çevrilir.
                        var word = row[x];
                        target[x * 4] = (byte)(word >> 8);
                        target[x * 4 + 1] = (byte)(word >> 16);
                        target[x * 4 + 2] = (byte)(word >> 24);
                        target[x * 4 + 3] = 255;
                    }
                }
            }
            return new Frame(pixels, width, height, stride) { Source = XboxPlayerPipe.FrameFormat(width, height, stream, stride) };
        }
        finally
        {
            if (converted != 0 && converted != pix) api.Destroy(&converted);
            api.Destroy(&pix);
        }
    }

    private sealed class Api
    {
        public required delegate* unmanaged<byte*, nuint, nint> ReadMem;
        public required delegate* unmanaged<nint, nint> ConvertTo32;
        public required delegate* unmanaged<nint, int> GetWidth;
        public required delegate* unmanaged<nint, int> GetHeight;
        public required delegate* unmanaged<nint, int> GetWpl;
        public required delegate* unmanaged<nint, nint> GetData;
        public required delegate* unmanaged<nint*, void> Destroy;
    }

    private static Api? Load()
    {
        foreach (var name in new[] { "liblept.so.5", "libleptonica.so.6", "libleptonica.so", "liblept.so", "libleptonica.dylib" })
        {
            if (!NativeLibrary.TryLoad(name, out var handle)) continue;
            try
            {
                return new Api
                {
                    ReadMem = (delegate* unmanaged<byte*, nuint, nint>)NativeLibrary.GetExport(handle, "pixReadMem"),
                    ConvertTo32 = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(handle, "pixConvertTo32"),
                    GetWidth = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(handle, "pixGetWidth"),
                    GetHeight = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(handle, "pixGetHeight"),
                    GetWpl = (delegate* unmanaged<nint, int>)NativeLibrary.GetExport(handle, "pixGetWpl"),
                    GetData = (delegate* unmanaged<nint, nint>)NativeLibrary.GetExport(handle, "pixGetData"),
                    Destroy = (delegate* unmanaged<nint*, void>)NativeLibrary.GetExport(handle, "pixDestroy"),
                };
            }
            catch (EntryPointNotFoundException)
            {
                NativeLibrary.Free(handle);
            }
        }
        return null;
    }
}

/// <summary>Sunucunun toplam işlemci yükü (/proc/stat); Windows'taki SystemCpuLoad'ın karşılığı. Saniyede en çok bir kez ölçülür.</summary>
internal sealed class LinuxCpuLoad
{
    private readonly object gate = new();
    private long sampledAt = long.MinValue;
    private ulong idle, total;

    public void Report(FrameCadence cadence)
    {
        if (Sample() is { } load) cadence.ReportCpuLoad(load);
    }

    public double? Sample()
    {
        var now = Environment.TickCount64;
        lock (gate)
        {
            if (sampledAt != long.MinValue && now - sampledAt < 1000) return null;
            if (Read() is not var (i, t)) return null;
            var first = sampledAt == long.MinValue;
            var (di, dt) = (i - idle, t - total);
            (idle, total, sampledAt) = (i, t, now);
            if (first || dt == 0) return null;
            return Math.Clamp(1 - (double)di / dt, 0, 1);
        }
    }

    /// <summary>"cpu  user nice system idle iowait irq softirq steal ..." satırı: boşta = idle + iowait.</summary>
    internal static (ulong Idle, ulong Total)? Parse(string line)
    {
        var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5 || parts[0] != "cpu") return null;
        ulong sum = 0, idleTime = 0;
        for (var i = 1; i < Math.Min(parts.Length, 9); i++)
        {
            if (!ulong.TryParse(parts[i], out var value)) return null;
            sum += value;
            if (i is 4 or 5) idleTime += value;
        }
        return (idleTime, sum);
    }

    private static (ulong, ulong)? Read()
    {
        try
        {
            using var reader = new StreamReader("/proc/stat");
            return reader.ReadLine() is { } line ? Parse(line) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }
}
