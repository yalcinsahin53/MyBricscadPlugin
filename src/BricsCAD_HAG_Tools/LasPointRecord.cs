namespace BricsCadHag;

/// <summary>
/// LAS point-record içindeki ortak alanları, record formatına göre güvenli offsetlerden okur.
/// Record byte'larını değiştirmez.
/// </summary>
internal static class LasPointRecord
{
    public static byte Classification(byte[] buffer, int offset, int pointFormat)
    {
        if (pointFormat is >= 0 and <= 5)
        {
            // LAS legacy point formats: classification byte offset 15,
            // alt 5 bit gerçek class, üst 3 bit synthetic/key-point/withheld flag.
            return (byte)(buffer[offset + 15] & 0x1F);
        }

        if (pointFormat is >= 6 and <= 10)
        {
            // LAS 1.4 new point formats: classification tam byte olarak offset 16.
            return buffer[offset + 16];
        }

        throw new NotSupportedException($"Point Format {pointFormat} classification okuması desteklenmiyor.");
    }
}
