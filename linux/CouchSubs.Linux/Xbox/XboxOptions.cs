// SPDX-License-Identifier: AGPL-3.0-only

namespace CouchSubs.Linux.Xbox;

/// <summary>
/// Xbox oyun sesinin sunucuda ne olacağı (<c>COUCHSUBS_XBOX_AUDIO</c>). Xbox uzaktan oynatma sürerken TV'nin sesini kapatıp
/// sesi bağlanan cihaza gönderir (docs/tv-kurulum.md, #379); ekransız sunucunun hoparlörü yoktur.
/// <list type="bullet">
/// <item><c>Off</c> (varsayılan): ses alınır ama çalınmaz (Windows'ta "Xbox sesini bu bilgisayarda çal" kapalıyken olanla aynı).</item>
/// <item><c>Alsa</c>: ses sunucunun ses çıkışından çalar (konteynere <c>/dev/snd</c> verilmeli; 3,5 mm → TV/ses çubuğu AUX).</item>
/// <item><c>Strip</c>: deneme. Xbox'a giden SDP teklifinde ses bölümü <c>inactive</c> yapılır; Xbox sesi hiç göndermezse
/// HDMI sesini (TV) açık bırakıp bırakmadığı gerçek cihazda sınanmalıdır (docs/linux-xbox-plan.md).</item>
/// </list>
/// </summary>
public enum XboxAudioMode { Off, Alsa, Strip }

/// <summary>Linux sunucusunun Xbox ayarları; ortam değişkenlerinden okunur.</summary>
public sealed record XboxOptions(XboxAudioMode Audio, int StreamWidth, int StreamHeight)
{
    /// <summary>Konsoldan istenen varsayılan çözünürlük: 720p. OCR yalnız altyazı şeridini okur; yazılımla H.264 çözme yükü
    /// 1080p'nin yarısı kadardır (eski dizüstü, GPU yok).</summary>
    public static XboxOptions Default { get; } = new(XboxAudioMode.Off, 1280, 720);

    public static XboxOptions FromEnvironment() => Parse(
        Environment.GetEnvironmentVariable("COUCHSUBS_XBOX_AUDIO"),
        Environment.GetEnvironmentVariable("COUCHSUBS_XBOX_RESOLUTION"));

    internal static XboxOptions Parse(string? audio, string? resolution)
    {
        var mode = audio?.Trim().ToLowerInvariant() switch
        {
            "alsa" => XboxAudioMode.Alsa,
            "strip" => XboxAudioMode.Strip,
            _ => XboxAudioMode.Off,
        };
        var (width, height) = resolution?.Trim().ToLowerInvariant() switch
        {
            "1080" or "1080p" => (1920, 1080),
            _ => (1280, 720),
        };
        return new XboxOptions(mode, width, height);
    }

    /// <summary>Oynatıcı sayfası sesi açsın mı (yalnız ALSA çıkışı varken).</summary>
    public bool PlayAudio => Audio == XboxAudioMode.Alsa;
}

/// <summary>SDP teklifinin ses bölümü (<see cref="XboxAudioMode.Strip"/>).</summary>
public static class XboxSdpAudio
{
    /// <summary>
    /// <c>m=audio</c> bölümlerinin yönü <c>inactive</c> yapılır. Bölüm silinmez: yanıttaki m= satırları yerel teklifle
    /// aynı sayıda ve sırada olmalı, yoksa tarayıcı yanıtı reddeder. Ses bölümü yoksa teklif aynen döner.
    /// </summary>
    public static string Silence(string sdp)
    {
        var newline = sdp.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        var lines = sdp.Split(newline);
        var inAudio = false;
        var hadDirection = false;
        var result = new List<string>(lines.Length + 1);
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];
            if (line.StartsWith("m=", StringComparison.Ordinal))
            {
                if (inAudio && !hadDirection) InsertDirection(result);
                inAudio = line.StartsWith("m=audio ", StringComparison.Ordinal);
                hadDirection = false;
            }
            else if (inAudio && line is "a=sendrecv" or "a=recvonly" or "a=sendonly" or "a=inactive")
            {
                line = "a=inactive";
                hadDirection = true;
            }
            result.Add(line);
        }
        if (inAudio && !hadDirection) InsertDirection(result);
        return string.Join(newline, result);

        // Yön satırı yoksa bölümün sonuna (sondaki boş satırdan önce) eklenir.
        static void InsertDirection(List<string> lines)
        {
            var at = lines.Count;
            while (at > 0 && lines[at - 1].Length == 0) at--;
            lines.Insert(at, "a=inactive");
        }
    }
}
