using System.Globalization;
using System.Text;

namespace BricsCadUnifiedMenu;

internal static class TableTextDecoder
{
    public static string Decode(string input, bool multiline)
    {
        var result = new StringBuilder();
        int depth = 0;
        for (int i = 0; i < input.Length; i++)
        {
            char ch = input[i];
            if (ch == '%' && i + 2 < input.Length && input[i + 1] == '%')
            {
                char code = char.ToLowerInvariant(input[i + 2]);
                if (code is 'c' or 'd' or 'p' or 'u' or 'o' or 'k')
                {
                    if (code == 'c') result.Append('Ø');
                    else if (code == 'd') result.Append('°');
                    else if (code == 'p') result.Append('±');
                    i += 2;
                    continue;
                }
            }
            if (!multiline) { result.Append(ch); continue; }
            if (ch == '{') { depth++; continue; }
            if (ch == '}')
            {
                if (--depth < 0) throw new InvalidOperationException("MText biçimlendirme parantezi geçersiz.");
                continue;
            }
            if (ch != '\\') { result.Append(ch); continue; }
            if (++i >= input.Length) throw new InvalidOperationException("MText biçimlendirmesi eksik.");
            char command = input[i];
            if (command is '\\' or '{' or '}') { result.Append(command); continue; }
            if (command == 'P') { result.Append('\n'); continue; }
            if (command == '~') { result.Append(' '); continue; }
            if (command is 'L' or 'l' or 'O' or 'o' or 'K' or 'k') continue;
            if (command == 'U' && i + 5 < input.Length && input[i + 1] == '+' &&
                ushort.TryParse(input.AsSpan(i + 2, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out ushort unicode))
            {
                result.Append((char)unicode);
                i += 5;
                continue;
            }
            if (command is 'H' or 'W' or 'F' or 'f' or 'C' or 'c' or 'Q' or 'T' or 'A' or 'p' or 'S')
            {
                int end = input.IndexOf(';', i + 1);
                if (end < 0) throw new InvalidOperationException("MText biçimlendirme sonlandırıcısı eksik.");
                if (command == 'S') result.Append(input.AsSpan(i + 1, end - i - 1).ToString().Replace('^', '/').Replace('#', '/'));
                i = end;
                continue;
            }
            throw new InvalidOperationException($"Desteklenmeyen MText biçimlendirme kodu: \\{command}.");
        }
        if (depth != 0) throw new InvalidOperationException("MText biçimlendirme parantezi kapalı değil.");
        return result.ToString();
    }
}
