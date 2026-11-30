namespace BricsCadHag;

public enum LasReadVersionPreference
{
    Auto = 0,
    Las12 = 12,
    Las13 = 13,
    Las14 = 14
}

public enum LasWriteVersionPreference
{
    SameAsSource = 0,
    Las12 = 12,
    Las13 = 13,
    Las14 = 14
}

internal static class LasVersionPolicy
{
    public static byte ResolveOutputMinor(LasHeaderInfo source, LasWriteVersionPreference preference) => preference switch
    {
        LasWriteVersionPreference.SameAsSource => source.VersionMinor,
        LasWriteVersionPreference.Las12 => 2,
        LasWriteVersionPreference.Las13 => 3,
        LasWriteVersionPreference.Las14 => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(preference))
    };

    public static void ValidateReadPreference(LasHeaderInfo source, LasReadVersionPreference preference)
    {
        if (preference == LasReadVersionPreference.Auto) return;

        byte expected = preference switch
        {
            LasReadVersionPreference.Las12 => 2,
            LasReadVersionPreference.Las13 => 3,
            LasReadVersionPreference.Las14 => 4,
            _ => throw new ArgumentOutOfRangeException(nameof(preference))
        };

        if (source.VersionMajor != 1 || source.VersionMinor != expected)
        {
            throw new InvalidDataException(
                $"Kaynak okuma sürümü LAS 1.{expected} seçildi; dosya header'ı LAS {source.VersionMajor}.{source.VersionMinor}. " +
                "Yanlış sürümle zorla yorumlama yapılmaz. 'Otomatik algıla' seçeneğini kullanın veya doğru sürümü seçin."
            );
        }
    }

    public static void ValidateOutputCompatibility(LasHeaderInfo source, byte targetMinor)
    {
        if (targetMinor is < 2 or > 4)
            throw new NotSupportedException($"Çıktı LAS 1.{targetMinor} desteklenmiyor.");

        int maxFormat = MaxPointFormat(targetMinor);
        if (source.PointFormat > maxFormat)
        {
            throw new NotSupportedException(
                $"Point Format {source.PointFormat}, LAS 1.{targetMinor} içinde geçerli değildir. " +
                $"LAS 1.{targetMinor} için byte-koruyucu maksimum Point Format {maxFormat}. " +
                "Point record düzenini dönüştürmeden veri kaybısız yazım mümkün olmadığı için bu seçim engellendi."
            );
        }

        if (targetMinor < 3 && source.StartWaveformDataPacketRecord != 0)
        {
            throw new NotSupportedException(
                "Kaynak LAS waveform packet verisi içeriyor. LAS 1.2 header'ında waveform başlangıç alanı bulunmadığı için " +
                "veri kaybısız LAS 1.2 çıktısı üretilemez. LAS 1.3 veya 1.4 seçin."
            );
        }

        if (targetMinor < 4 && (source.StartFirstEvlr != 0 || source.EvlrCount != 0))
        {
            throw new NotSupportedException(
                "Kaynak LAS EVLR içeriyor. EVLR yalnız LAS 1.4 header'ında temsil edilebilir; " +
                "veri kaybısız çıktı için LAS 1.4 seçin."
            );
        }

        if (targetMinor <= 3 && source.PointCount > uint.MaxValue)
        {
            throw new NotSupportedException(
                $"Kaynak nokta sayısı {source.PointCount:N0}. LAS 1.2/1.3 legacy point count alanı en fazla {uint.MaxValue:N0} nokta taşır. " +
                "Güvenli çıktı için LAS 1.4 seçin."
            );
        }
    }

    public static ushort StandardHeaderSize(byte minor) => minor switch
    {
        2 => 227,
        3 => 235,
        4 => 375,
        _ => throw new NotSupportedException($"LAS 1.{minor} desteklenmiyor.")
    };

    public static int MaxPointFormat(byte minor) => minor switch
    {
        2 => 3,
        3 => 5,
        4 => 10,
        _ => -1
    };

    public static string ReadLabel(LasReadVersionPreference preference) => preference switch
    {
        LasReadVersionPreference.Auto => "Otomatik algıla",
        LasReadVersionPreference.Las12 => "LAS 1.2",
        LasReadVersionPreference.Las13 => "LAS 1.3",
        LasReadVersionPreference.Las14 => "LAS 1.4",
        _ => preference.ToString()
    };

    public static string WriteLabel(LasWriteVersionPreference preference, LasHeaderInfo source)
    {
        byte minor = ResolveOutputMinor(source, preference);
        return preference == LasWriteVersionPreference.SameAsSource
            ? $"Kaynakla aynı (LAS 1.{minor})"
            : $"LAS 1.{minor}";
    }
}
