using System.Text;

namespace BricsCadHag;

/// <summary>
/// Kullanıcı tanımlı HAG sınıflarına LAS sınıf kodu atar.
/// 0-63 arası standart LAS sınıfları için rezervedir (kullanılamaz).
/// İlk özel sınıf 222'den başlar, sonraki her sınıf +1 artar (222, 223, 224, ...).
/// Mevcut nokta bulutunda 222+ bir değer bizim kodumuzla çakışırsa uyarı verilir
/// ve 222-255 arasında boş bir kod rastgele atanır.
/// </summary>
internal sealed class ClassCodeManager
{
    public const byte FirstCustomCode = 222;
    public const byte MaxCode = 255;

    private readonly Random _rng;
    private readonly HashSet<byte> _usedCodes;   // nokta bulutunda zaten kullanılan kodlar
    private readonly List<byte> _assignedCodes;  // bu oturumda atanan kodlar (sıralı)
    private readonly List<string> _collisionWarnings = new();

    public ClassCodeManager(IEnumerable<byte> existingClassifications, Random? rng = null)
    {
        _rng = rng ?? new Random();
        _usedCodes = new HashSet<byte>(existingClassifications);
        _assignedCodes = new List<byte>();
    }

    public IReadOnlyList<string> CollisionWarnings => _collisionWarnings;

    /// <summary>
    /// Sıradaki sınıfa kod atar. Çakışma yoksa sıralı (222, 223, ...); çakışma varsa 222-255 arası rastgele boş kod.
    /// </summary>
    public byte AssignNextCode(string className)
    {
        // Önce sıralı aday: 222, 223, ...
        byte sequential = unchecked((byte)(FirstCustomCode + _assignedCodes.Count));
        if (sequential <= MaxCode && !_usedCodes.Contains(sequential))
        {
            _assignedCodes.Add(sequential);
            _usedCodes.Add(sequential);
            return sequential;
        }

        // Sıralı aday çakışıyor ya da aralık dışı: rastgele boş kod bul
        byte randomCode = FindRandomFreeCode();
        if (randomCode == 0)
            throw new InvalidOperationException("222-255 arasında boş sınıf kodu kalmadı.");

        _collisionWarnings.Add(
            $"'{className}' için planlanan sınıf kodu nokta bulutuyla çakıştığı için {randomCode} kodu atandı.");

        _assignedCodes.Add(randomCode);
        _usedCodes.Add(randomCode);
        return randomCode;
    }

    private byte FindRandomFreeCode()
    {
        // 222-255 arası boş kodları topla, rastgele birini seç
        var free = new List<byte>();
        for (int c = FirstCustomCode; c <= MaxCode; c++)
            if (!_usedCodes.Contains((byte)c))
                free.Add((byte)c);

        if (free.Count == 0) return 0;
        return free[_rng.Next(free.Count)];
    }

    /// <summary>Atanan kodları (sırasıyla) ve isimleri eşler.</summary>
    public IReadOnlyDictionary<byte, string> BuildLookup(IReadOnlyList<string> classNames)
    {
        var map = new Dictionary<byte, string>();
        for (int i = 0; i < Math.Min(_assignedCodes.Count, classNames.Count); i++)
            map[_assignedCodes[i]] = classNames[i];
        return map;
    }

    /// <summary>i. sınıfa atanan kodu döndürür.</summary>
    public byte CodeAt(int index) => _assignedCodes[index];
}
