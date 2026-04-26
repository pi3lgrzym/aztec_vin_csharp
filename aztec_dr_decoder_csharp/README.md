# Dekoder Aztec - Polski Dowod Rejestracyjny (C# / .NET 8 / WinForms)

Aplikacja w C# z GUI WinForms do dekodowania kodow Aztec z polskich dowodow
rejestracyjnych pojazdow. Skaner 2D wpisuje zawartosc kodu w pole tekstowe
(jak klawiatura), a aplikacja automatycznie dekoduje dane i wyswietla wszystkie
pola dokumentu w czytelnej tabeli.

## Format danych

Polskie dowody rejestracyjne (PWPW) koduja dane wg schematu:

1. Tekst zrodlowy (UCS-2LE / UTF-16LE), pola rozdzielone znakiem `|`
2. Kompresja algorytmem **NRV2E (8-bit)** z biblioteki UCL
3. Prefiks 4-bajtowy (little-endian uint32) = dlugosc nieskompresowanych danych
4. Calosc zakodowana w **Base64**
5. Wynik osadzony w kodzie graficznym **Aztec 2D**

Aplikacja zawiera wlasna implementacje dekompresora NRV2E_8 w czystym C#
(port z UCL 1.03, autor Markus F.X.J. Oberhumer). **Brak zewnetrznych zaleznosci**
poza .NET 8.

## Funkcje

- Pole na zeskanowanie/wklejenie surowych danych Base64
- Automatyczne dekodowanie po zakonczeniu skanu (skaner zwykle dodaje Enter)
- Reczne dekodowanie (Ctrl+Enter lub przycisk)
- Wczytywanie z pliku tekstowego
- Kopiowanie zdekodowanego wyniku do schowka
- **Eksport do TXT / CSV / JSON** (przycisk "Eksport do pliku...")
- Tabelaryczny widok ~65 pol z czytelnymi etykietami (A, B, C.1.1, D.1, E, F.1, ...)
- Dodatkowy CLI (osobny projekt `cli`) do testow / pipe'owania

## Struktura projektu

```
aztec_dr_decoder_csharp/
  src/
    AztecDR.csproj           - projekt WinForms (GUI)
    AztecDecoder.cs          - rdzen logiki (Base64 + NRV2E_8 + parsing) - 280 linii
    MainForm.cs              - okno glowne WinForms
    MainForm.Designer.cs     - boilerplate designer
    Program.cs               - entry point
    app.manifest             - DPI awareness
  cli/
    AztecCli.csproj          - projekt CLI (multiplatformowy)
    Program.cs               - prosty CLI
  README.md
```

## Budowanie - Windows

### Wariant A: Visual Studio 2022 (najprosciej)

1. Zainstaluj **Visual Studio 2022** (Community wystarczy) z workloadem
   ".NET desktop development".
2. Otworz `src\AztecDR.csproj` w Visual Studio.
3. F5 - aplikacja sie buduje i uruchamia.

### Wariant B: dotnet CLI z linii polecen

```cmd
:: Wymagane: .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0)

cd src
dotnet build -c Release
dotnet run -c Release

:: Lub publikacja jednoplikowa (single .exe):
dotnet publish -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true

:: Wynikowy exe: src\bin\Release\net8.0-windows\win-x64\publish\AztecDR.exe
```

### Build CLI (test)

```cmd
cd cli
dotnet build -c Release
dotnet run -c Release -- "<base64-string>"
```

CLI dziala tez na Linux/macOS (target `net8.0`).

## Uzycie skanera 2D

Wiekszosc skanerow 2D (Honeywell, Datalogic, Zebra, Newland, ...) dziala w trybie
**HID Keyboard Wedge** - zachowuje sie jak klawiatura, na koncu skanu wpisuje Enter.

1. Uruchom `AztecDR.exe`
2. Kliknij w pole "Surowe dane ze skanera (Base64)"
3. Zeskanuj kod Aztec z dowodu - tekst zostanie wpisany do pola
4. Po zakonczeniu skanu (Enter ze skanera) aplikacja zdekoduje dane automatycznie
   i wyswietli pola w tabeli ponizej

Jesli wylaczysz auto-dekodowanie, nacisnij **Ctrl+Enter** lub przycisk **"Dekoduj"**.

## CLI

```bash
dotnet run --project cli -- "<base64-string>"
echo "<base64>" | dotnet run --project cli
```

## Pole rodzaju paliwa (P.3)

Kod | Znaczenie
----|----------
P   | benzyna
D   | olej napedowy
M   | mieszanka paliwo-olej
LPG | gaz plynny propan-butan
CNG | gaz ziemny sprezony (metan)
H   | wodor
LNG | gaz ziemny skroplony (metan)
BD  | biodiesel
E85 | etanol
EE  | energia elektryczna
999 | inne

## Licencja

Implementacja dekompresora NRV2E_8 jest portem z biblioteki UCL 1.03
(GPL-2.0+, Markus F.X.J. Oberhumer). Z tego powodu calosc projektu jest
objeta licencja **GPL-2.0+**.

## Specyfikacja pol

Lista pol jest opisana w `src/AztecDecoder.cs` (tablica `FieldLabels`).
Format zgodny z dokumentacja: https://github.com/dex4er/drpdecompress
