using System.Text;
using System.Text.Json;

namespace BricsCadHag;

/// <summary>
/// Sınıflandırma işlemine ait metadata'yı LAS 1.4 dosyasına yazılacak VLR'ler halinde üretir:
///   1) Classification Lookup VLR (standart recordId 0)  -> class kodu -> isim eşlemesi
///   2) Extra Bytes VLR (standart recordId 4)            -> nokta başına HAG değeri (sürekli değer)
///   3) Custom metadata VLR (userID "HAGTOOLS", recordId 222) -> Code/NameTR/NameEN/Method/Confidence (JSON)
/// </summary>
internal static class VlrBuilder
{
    public const string CustomUserId = "HAGTOOLS";
    public const ushort CustomRecordId = 222;
    public const string ExtraBytesDescription = "Height Above Ground (metre)";
    public const string HagExtraName = "HAG";

    /// <summary>Sınıf kodu -> isim eşlemesi için standart Classification Lookup VLR içeriği.</summary>
    public static byte[] BuildClassificationLookup(IReadOnlyDictionary<byte, string> classNames)
    {
        // Classification Lookup VLRs are a variable list of 16-byte records, not a 256-entry array.
        // Legacy LAS char fields are ASCII; full Unicode names remain in our JSON metadata VLR.
        var descriptions = new SortedDictionary<byte, string>();
        foreach (var item in classNames)
        {
            string asciiName = item.Value.Replace("≤", "<=").Replace("≥", ">=")
                .Replace("ı", "i").Replace("İ", "I").Replace("ş", "s").Replace("Ş", "S")
                .Replace("ğ", "g").Replace("Ğ", "G").Replace("ü", "u").Replace("Ü", "U")
                .Replace("ö", "o").Replace("Ö", "O").Replace("ç", "c").Replace("Ç", "C");
            descriptions[item.Key] = asciiName;
        }

        var aliases = new Dictionary<byte, byte>();
        var ambiguousAliases = new HashSet<byte>();
        foreach (byte code in classNames.Keys)
        {
            byte legacyCode = (byte)(code & 0x1F);
            if (!aliases.TryAdd(legacyCode, code)) ambiguousAliases.Add(legacyCode);
        }
        foreach (var alias in aliases)
        {
            if (ambiguousAliases.Contains(alias.Key) || descriptions.ContainsKey(alias.Key)) continue;
            descriptions[alias.Key] = descriptions[alias.Value];
        }

        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        foreach (var item in descriptions)
        {
            writer.Write(item.Key);
            byte[] text = Encoding.ASCII.GetBytes(item.Value);
            byte[] description = new byte[15];
            Array.Copy(text, description, Math.Min(text.Length, description.Length));
            writer.Write(description);
        }
        writer.Flush();
        return stream.ToArray();
    }

    /// <summary>Nokta başına HAG değeri için standart Extra Bytes VLR içeriği.</summary>
    public static byte[] BuildExtraBytesVlr()
    {
        // Extra Bytes VLR (recordId 4) tek "extra byte" tanımlar:
        //   reserved (2) + dataType (1) + options (1) + name (32) + unused (4)
        //   noData (3 x dataType size) + min (3 x) + max (3 x)
        //   scale (3 x) + offset (3 x) + description (32)
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        w.Write((ushort)0);                    // reserved
        w.Write((byte)10);                     // dataType = 10 (double, 8 byte)
        w.Write((byte)1);                      // no-data value is present

        byte[] name = new byte[32];
        var nb = Encoding.ASCII.GetBytes(HagExtraName);
        Array.Copy(nb, name, Math.Min(nb.Length, name.Length));
        w.Write(name);                         // name (32)

        w.Write((uint)0);                      // unused (4)

        // noData, min, max (her biri double = 8 byte)
        w.Write(double.NaN); w.Write(0.0); w.Write(0.0);  // noData (double)
        w.Write(0.0); w.Write(0.0); w.Write(0.0);  // min (double)
        w.Write(0.0); w.Write(0.0); w.Write(0.0);  // max (double)

        // scale (3 x double), offset (3 x double)
        // HAG is already stored in metres as a double, not in centimetres.
        w.Write(1.0); w.Write(1.0); w.Write(1.0);   // identity scale (options: disabled)
        w.Write(0.0);  w.Write(0.0); w.Write(0.0);  // offset

        byte[] dsc = new byte[32];
        var db = Encoding.ASCII.GetBytes(ExtraBytesDescription);
        Array.Copy(db, dsc, Math.Min(db.Length, dsc.Length));
        w.Write(dsc);                          // description (32)

        w.Flush();
        return ms.ToArray();
    }

    /// <summary>HAGTools'a özel tam metadata (Code/NameTR/NameEN/Method/Confidence) VLR içeriği.</summary>
    public static byte[] BuildCustomMetadataVlr(
        byte classCode,
        string nameTr,
        string nameEn,
        string method,
        double confidence)
    {
        var payload = new
        {
            Code = classCode,
            NameTR = nameTr,
            NameEN = nameEn,
            Method = method,
            Confidence = confidence,
            SchemaVersion = 1
        };
        string json = JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = false });
        return Encoding.UTF8.GetBytes(json);
    }

    /// <summary>Bir VLR'yi header(54) + data olarak yazar ve sonraki offset'i döndürür.</summary>
    public static long WriteVlr(
        Stream stream,
        long position,
        string userId,
        ushort recordId,
        byte[] data,
        string description)
    {
        stream.Position = position;

        var header = new byte[54];
        using (var ms = new MemoryStream(header))
        using (var w = new BinaryWriter(ms))
        {
            w.Write((ushort)0);                // reserved
            byte[] uid = new byte[16];
            var ub = Encoding.ASCII.GetBytes(userId);
            Array.Copy(ub, uid, Math.Min(ub.Length, uid.Length));
            w.Write(uid);                      // user ID (16)
            w.Write(recordId);                 // record ID (2)
            w.Write((ushort)data.Length);      // record length after header (2)
            byte[] dsc = new byte[32];
            var db = Encoding.ASCII.GetBytes(description);
            Array.Copy(db, dsc, Math.Min(db.Length, dsc.Length));
            w.Write(dsc);                      // description (32)
        }
        stream.Write(header, 0, header.Length);
        stream.Write(data, 0, data.Length);
        return position + 54 + data.Length;
    }
}
