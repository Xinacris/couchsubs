// SPDX-License-Identifier: AGPL-3.0-only

using CouchSubs.RemotePlay;
using CouchSubs.Shell;

namespace CouchSubs.Linux;

/// <summary>
/// Konsola bağlanmadan görüntü veren kaynak (ör. ileride HDMI yakalama kartı, V4L2). Denetleyici bunu Windows/Mac'teki
/// "seçilen pencere" yolundan kullanır (<see cref="IAppServices.CaptureWindows"/>, <see cref="IAppServices.MakeCaptureWindowStream"/>;
/// Xbox'ta <see cref="XboxFrameSource.CaptureWindow"/>): CouchSubs Xbox'a bağlanmaz, TV sesi kesilmez. Yeni kaynak eklemek
/// Xbox yayın yoluna dokunmaz; yalnız <see cref="CaptureSources.Register"/> çağrılır.
/// </summary>
public interface ICaptureSource
{
    /// <summary>Panelde görünen ad (ör. "Yakalama kartı", "/dev/video0").</summary>
    WindowCaptureTarget Target { get; }

    /// <summary>Kare veren oturum; başlatmayı denetleyici yapar.</summary>
    IStreamSession Open();
}

/// <summary>Kayıtlı görüntü kaynakları. Bugün boştur; bir V4L2 kaynağı eklenince panel ve denetleyici onu görür.</summary>
public sealed class CaptureSources
{
    private readonly List<ICaptureSource> sources = [];
    private readonly object gate = new();

    public void Register(ICaptureSource source)
    {
        lock (gate) sources.Add(source);
    }

    public IReadOnlyList<WindowCaptureTarget> Targets()
    {
        lock (gate) return [.. sources.Select(source => source.Target)];
    }

    public IStreamSession Open(WindowCaptureTarget target)
    {
        ICaptureSource? source;
        lock (gate) source = sources.FirstOrDefault(item => item.Target == target);
        return source?.Open() ?? throw new InvalidOperationException(Program.Text.Language == "tr"
            ? "Seçilen görüntü kaynağı bu sunucuda yok."
            : "The selected picture source isn't available on this server.");
    }
}
