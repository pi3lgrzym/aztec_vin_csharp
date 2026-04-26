// Dekoder kodu Aztec z polskiego dowodu rejestracyjnego pojazdu (DR).
//
// Format danych w kodzie Aztec:
//   1) Tekst UCS-2LE (UTF-16LE) z polami rozdzielonymi znakiem '|'
//   2) Skompresowany algorytmem NRV2E (8-bit) z biblioteki UCL
//   3) Z prefiksem 4-bajtowym = dlugosc nieskompresowanych danych (LE uint32)
//   4) Calosc zakodowana Base64
//
// Implementacja NRV2E_8 portowana z UCL 1.03 (Markus F.X.J. Oberhumer, GPL-2.0+).

using System;
using System.Collections.Generic;
using System.Text;

namespace AztecDR;

public sealed class Field
{
    public string Label { get; set; } = "";
    public string Value { get; set; } = "";
}

public sealed class DecodeResult
{
    public bool Ok { get; set; }
    public string Error { get; set; } = "";
    public byte[] Raw { get; set; } = Array.Empty<byte>();
    public string RawText { get; set; } = "";
    public List<Field> Fields { get; } = new();
}

public static class AztecDecoder
{
    // ---------- Glowne API ----------
    public static DecodeResult Decode(string scannedInput)
    {
        var r = new DecodeResult();

        // 1) Base64 (ignoruje whitespace i smieci ze skanera)
        byte[] bin = Base64Decode(scannedInput);
        if (bin.Length < 8)
        {
            r.Error = $"Za malo danych po dekodowaniu base64 (otrzymano {bin.Length} bajtow). " +
                      "Czy to na pewno kod z dowodu rejestracyjnego?";
            return r;
        }

        // 2) Pierwsze 4 bajty = dlugosc nieskompresowanych danych (LE uint32)
        uint expectedSize = (uint)bin[0]
                          | (uint)bin[1] << 8
                          | (uint)bin[2] << 16
                          | (uint)bin[3] << 24;

        if (expectedSize == 0 || expectedSize > 1024 * 1024)
        {
            r.Error = $"Niepoprawny prefiks dlugosci ({expectedSize} bajtow). Format danych nie jest rozpoznany.";
            return r;
        }

        // 3) NRV2E_8 dekompresja od bajtu 4
        byte[]? raw = Nrv2eDecompress8(bin, 4, bin.Length - 4, (int)expectedSize);
        if (raw == null)
        {
            r.Error = $"Blad dekompresji NRV2E. Spodziewana dlugosc: {expectedSize} bajtow, " +
                      $"dane wejsciowe: {bin.Length - 4} bajtow.";
            return r;
        }

        r.Raw = raw;
        r.RawText = Encoding.Unicode.GetString(raw);  // UCS-2LE = UTF-16LE

        // 4) Podzial po '|'
        string[] values = r.RawText.Split('|');

        for (int i = 0; i < values.Length; i++)
        {
            string label = i < FieldLabels.Length ? FieldLabels[i] : $"Pole {i}";
            string val = values[i];
            if (i == 50 && !string.IsNullOrEmpty(val))
            {
                val = FuelDescription(val);
            }
            r.Fields.Add(new Field { Label = label, Value = val });
        }

        r.Ok = true;
        return r;
    }

    // ---------- Base64 ----------
    public static byte[] Base64Decode(string input)
    {
        var output = new List<byte>(input.Length * 3 / 4);
        int buf = 0, bits = 0;

        foreach (char c in input)
        {
            if (c == '=') break;
            int v = B64Val(c);
            if (v < 0) continue;
            buf = (buf << 6) | v;
            bits += 6;
            if (bits >= 8)
            {
                bits -= 8;
                output.Add((byte)((buf >> bits) & 0xFF));
            }
        }
        return output.ToArray();
    }

    private static int B64Val(char c)
    {
        if (c >= 'A' && c <= 'Z') return c - 'A';
        if (c >= 'a' && c <= 'z') return c - 'a' + 26;
        if (c >= '0' && c <= '9') return c - '0' + 52;
        if (c == '+') return 62;
        if (c == '/') return 63;
        return -1;
    }

    // ---------- NRV2E_8 dekompresor ----------
    // Port z C: ucl/n2e_d.c (GPL-2.0+, M. F. X. J. Oberhumer).
    // src[srcOffset..srcOffset+srcLen-1] -> bufor wynikowy o rozmiarze expectedSize.
    // Zwraca null gdy stream uszkodzony lub null gdy oczekiwany rozmiar nie zostal osiagniety.
    public static byte[]? Nrv2eDecompress8(byte[] src, int srcOffset, int srcLen, int expectedSize)
    {
        if (srcLen < 0 || srcOffset < 0 || srcOffset + srcLen > src.Length) return null;

        var dst = new byte[expectedSize];
        uint bb = 0;        // bit buffer
        int  ilen = 0;      // bajty zuzyte ze src
        int  olen = 0;      // bajty zapisane do dst
        uint last_m_off = 1;
        int  oend = expectedSize;

        // GETBIT macro inline
        // Zwraca kolejny bit (MSB-first per byte) ze strumienia src.
        // Modyfikuje 'bb' i 'ilen'.
        uint GetBit()
        {
            if ((bb & 0x7F) != 0)
            {
                bb <<= 1;
            }
            else
            {
                if (ilen >= srcLen) return 0;            // strumien wyczerpany
                bb = ((uint)src[srcOffset + ilen] * 2) + 1;
                ilen++;
            }
            return (bb >> 8) & 1;
        }

        try
        {
            while (true)
            {
                // Literal run: kopiuj bajty dopoki getbit() == 1
                while (GetBit() != 0)
                {
                    if (ilen >= srcLen) return null;
                    if (olen >= oend) return null;
                    dst[olen++] = src[srcOffset + ilen++];
                }

                // m_off (offset wstecz)
                uint m_off = 1;
                while (true)
                {
                    m_off = m_off * 2 + GetBit();
                    if (m_off > 0xFFFFFF + 3) return null;
                    if (GetBit() != 0) break;
                    m_off = (m_off - 1) * 2 + GetBit();
                }

                uint m_len;
                if (m_off == 2)
                {
                    m_off = last_m_off;
                    m_len = GetBit();
                }
                else
                {
                    if (ilen >= srcLen) return null;
                    m_off = (m_off - 3) * 256 + src[srcOffset + ilen++];
                    if (m_off == 0xFFFFFFFFu) break;     // koniec strumienia
                    m_len = (m_off ^ 0xFFFFFFFFu) & 1;
                    m_off >>= 1;
                    last_m_off = ++m_off;
                }

                if (m_len != 0)
                {
                    m_len = 1 + GetBit();
                }
                else if (GetBit() != 0)
                {
                    m_len = 3 + GetBit();
                }
                else
                {
                    m_len = 1;
                    while (true)
                    {
                        m_len = m_len * 2 + GetBit();
                        if (m_len >= (uint)oend) return null;
                        if (GetBit() != 0) break;
                    }
                    m_len += 3;
                }

                m_len += (m_off > 0x500u) ? 1u : 0u;

                if ((long)olen + m_len + 1 > oend) return null;
                if (m_off > (uint)olen) return null;

                // Kopiuj m_len+1 bajtow, pre-decrement (jak w UCL)
                int m_pos = olen - (int)m_off;
                dst[olen++] = dst[m_pos++];
                do
                {
                    dst[olen++] = dst[m_pos++];
                } while (--m_len > 0);
            }
        }
        catch (IndexOutOfRangeException)
        {
            return null;
        }

        Array.Resize(ref dst, olen);
        return dst;
    }

    // ---------- Etykiety pol polskiego dowodu rejestracyjnego ----------
    // Zgodne ze specyfikacja: https://github.com/dex4er/drpdecompress
    private static readonly string[] FieldLabels =
    {
        "Identyfikator formatu",
        "Seria DR",
        "Kod terytorialny urzedu rejestrujacego",
        "Organ wydajacy (linia 1)",
        "Organ wydajacy (linia 2)",
        "Organ wydajacy (linia 3)",
        "Organ wydajacy (linia 4)",
        "A   - Numer rejestracyjny",
        "D.1 - Marka pojazdu",
        "D.2 - Typ pojazdu",
        "D.2 - Wariant",
        "D.2 - Wersja",
        "D.3 - Model pojazdu",
        "E   - Numer VIN / nadwozia / podwozia / ramy",
        "I   - Data wydania dowodu rejestracyjnego",
        "H   - Okres waznosci dowodu",
        "C.1.1 - Pelne nazwisko / nazwa posiadacza",
        "C.1.1 - Imie posiadacza",
        "C.1.1 - Nazwisko posiadacza",
        "C.1.1 - Nazwa posiadacza",
        "C.1.2 - Numer PESEL / REGON posiadacza",
        "C.1.3 - Kod pocztowy posiadacza",
        "C.1.3 - Miejscowosc posiadacza",
        "C.1.3 - Gmina posiadacza",
        "C.1.3 - Ulica posiadacza",
        "C.1.3 - Nr domu posiadacza",
        "C.1.3 - Nr mieszkania posiadacza",
        "C.2.1 - Pelne nazwisko / nazwa wlasciciela",
        "C.2.1 - Imie wlasciciela",
        "C.2.1 - Nazwisko wlasciciela",
        "C.2.1 - Nazwa wlasciciela",
        "C.2.2 - Numer PESEL / REGON wlasciciela",
        "C.2.3 - Kod pocztowy wlasciciela",
        "C.2.3 - Miejscowosc wlasciciela",
        "C.2.3 - Gmina wlasciciela",
        "C.2.3 - Ulica wlasciciela",
        "C.2.3 - Nr domu wlasciciela",
        "C.2.3 - Nr mieszkania wlasciciela",
        "F.1 - Maks. masa calkowita pojazdu (kg)",
        "F.2 - Dop. masa calkowita pojazdu (kg)",
        "F.3 - Dop. masa calkowita zespolu pojazdow (kg)",
        "G   - Masa wlasna pojazdu (kg)",
        "J   - Kategoria pojazdu",
        "K   - Numer swiadectwa homologacji typu",
        "L   - Liczba osi",
        "O.1 - Maks. masa przyczepy z hamulcem (kg)",
        "O.2 - Maks. masa przyczepy bez hamulca (kg)",
        "Q   - Stosunek mocy do masy wlasnej (kW/kg)",
        "P.1 - Pojemnosc silnika (cm3)",
        "P.2 - Maks. moc netto silnika (kW)",
        "P.3 - Rodzaj paliwa",
        "B   - Data pierwszej rejestracji",
        "S.1 - Liczba miejsc siedzacych",
        "S.2 - Liczba miejsc stojacych",
        "Rodzaj pojazdu",
        "Przeznaczenie",
        "Rok produkcji",
        "Dopuszczalna ladownosc",
        "Najwiekszy dop. nacisk osi (kN)",
        "Numer karty pojazdu",
        "Kod identyfikacyjny",
        "Rodzaj - kod",
        "Podrodzaj - kod",
        "Przeznaczenie - kod",
        "Pole 64",
        "Pole 65",
    };

    private static string FuelDescription(string code) => code switch
    {
        "P"   => code + "  (benzyna)",
        "D"   => code + "  (olej napedowy)",
        "M"   => code + "  (mieszanka paliwo-olej)",
        "LPG" => code + " (gaz plynny propan-butan)",
        "CNG" => code + " (gaz ziemny sprezony - metan)",
        "H"   => code + "  (wodor)",
        "LNG" => code + " (gaz ziemny skroplony - metan)",
        "BD"  => code + " (biodiesel)",
        "E85" => code + " (etanol)",
        "EE"  => code + " (energia elektryczna)",
        "999" => code + " (inne)",
        _     => code,
    };
}
