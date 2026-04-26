// Prosty CLI test do weryfikacji parsera (multiplatformowy, bez Windows Forms).
// Uzycie:
//   dotnet run --project cli -- "<base64-string>"
//   echo "<base64>" | dotnet run --project cli

using AztecDR;
using System;
using System.IO;

string input;
if (args.Length >= 1)
{
    input = args[0];
}
else
{
    input = Console.In.ReadToEnd();
}

var res = AztecDecoder.Decode(input);
if (!res.Ok)
{
    Console.Error.WriteLine("[BLAD] " + res.Error);
    return 1;
}

Console.WriteLine("=== Pola dowodu rejestracyjnego ===");
foreach (var f in res.Fields)
{
    Console.WriteLine($"{f.Label}: {f.Value}");
}
Console.WriteLine();
Console.WriteLine($"=== Surowe rozpakowane dane ({res.Raw.Length} bajtow) ===");
Console.WriteLine(res.RawText);
return 0;
