using System.Security.Cryptography;
using System.Text;

namespace EnglishNews.Core.Media;

public static class AudioTimingRules
{
    private static readonly int[] Rates = [44100, 48000, 32000];
    private static readonly int[] HighBitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
    private static readonly int[] LowBitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
    public const int AlgorithmVersion = 1;
    public static string Hash(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
    public static string TextHash(IEnumerable<string> sentences) => Hash(Encoding.UTF8.GetBytes(string.Join("\n", sentences)));
    public static string Voice(AudioKind kind) => kind == AudioKind.MediumAmerican ? "american" : kind == AudioKind.Medium ? "default" : "british";
    public static bool IsReference(AudioKind kind) => kind is AudioKind.Medium or AudioKind.MediumAmerican or AudioKind.MediumBritish;

    public static string? Validate(double[]? starts, double[]? ends, int count, double duration, int unmatched)
    {
        if (starts is null || count == 0 || starts.Length != count) return "句數與課文不一致。";
        if (unmatched < 0 || unmatched > count) return "未對上句數無效。";
        if (starts.Any(x => !double.IsFinite(x) || x < 0 || x >= duration) || starts.Zip(starts.Skip(1)).Any(x => x.First >= x.Second))
            return "起點必須嚴格遞增且在音檔長度內。";
        if (ends is not null && (ends.Length != count || ends.Where((x, i) => !double.IsFinite(x) || x <= starts[i] || x > duration || (i + 1 < count && x > starts[i + 1])).Any()))
            return "句尾必須在句首之後、下一句之前且不超過音檔長度。";
        return null;
    }

    /// <summary>逐 MPEG Layer III frame 加總，支援 VBR、MPEG 1/2/2.5，不依檔案大小估時。</summary>
    public static double Mp3Duration(ReadOnlySpan<byte> data)
    {
        var offset = 0;
        if (data.Length >= 10 && data[..3].SequenceEqual("ID3"u8))
            offset = 10 + ((data[6] & 127) << 21 | (data[7] & 127) << 14 | (data[8] & 127) << 7 | data[9] & 127) + ((data[5] & 16) != 0 ? 10 : 0);
        double seconds = 0;
        while (offset + 4 <= data.Length)
        {
            var h = data[offset..];
            var version = h[1] >> 3 & 3;
            var bitrateIndex = h[2] >> 4;
            var rateIndex = h[2] >> 2 & 3;
            if (h[0] != 255 || (h[1] & 224) != 224 || (h[1] >> 1 & 3) != 1 || version == 1 || bitrateIndex is 0 or 15 || rateIndex == 3)
            {
                offset++;
                continue;
            }
            var rate = Rates[rateIndex] / (version == 3 ? 1 : version == 2 ? 2 : 4);
            var length = (version == 3 ? 144000 : 72000) * (version == 3 ? HighBitrates : LowBitrates)[bitrateIndex] / rate + (h[2] >> 1 & 1);
            if (offset + length > data.Length) break;
            seconds += (version == 3 ? 1152d : 576d) / rate;
            offset += length;
        }
        return seconds;
    }
}
