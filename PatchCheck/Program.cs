// Run by patch-check.ps1. Checks, without starting the game, that what the plugin uses is still there.
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;
using Lumina.Excel.Sheets;

if (args.Length != 4)
{
    Console.WriteLine("usage: PatchCheck <plugin dll> <Dalamud folder> <game folder> <installed plugins folder>");
    return 2;
}

var (pluginDll, dalamud, game, installed) = (args[0], args[1], args[2], args[3]);
var failures = 0;
void Report(bool ok, string what)
{
    if (!ok) failures++;
    Console.WriteLine($"{(ok ? "ok  " : "FAIL")} {what}");
}

using var pluginFile = new PEReader(File.OpenRead(pluginDll));
var plugin = pluginFile.GetMetadataReader();

// ---- game functions: everything the plugin calls through FFXIVClientStructs ----
Console.WriteLine("\nGame functions");
var structsPath = Path.Combine(dalamud, "FFXIVClientStructs.dll");
using var structsFile = new PEReader(File.OpenRead(structsPath));
var structs = structsFile.GetMetadataReader();
var attributes = new Dictionary<string, (string Kind, string Pattern)>();
foreach (var typeHandle in structs.TypeDefinitions)
{
    var type = structs.GetTypeDefinition(typeHandle);
    foreach (var handle in type.GetMethods())
    {
        var method = structs.GetMethodDefinition(handle);
        foreach (var a in method.GetCustomAttributes().Select(structs.GetCustomAttribute))
        {
            var kind = AttributeName(structs, a);
            if (kind is not ("MemberFunctionAttribute" or "StaticAddressAttribute" or "VirtualFunctionAttribute")) continue;
            var value = structs.GetBlobReader(a.Value);
            value.ReadUInt16();
            attributes[$"{FullName(structs, type)}.{structs.GetString(method.Name)}"] =
                (kind, kind == "VirtualFunctionAttribute" ? $"{value.ReadUInt32()}" : value.ReadSerializedString() ?? "");
        }
    }
}

var code = GameCode(Path.Combine(game, "ffxiv_dx11.exe"));
var byPosition = new List<string>();
var patterns = 0;
foreach (var handle in plugin.MemberReferences)
{
    var member = plugin.GetMemberReference(handle);
    if (member.Parent.Kind != HandleKind.TypeReference) continue;
    var type = plugin.GetTypeReference((TypeReferenceHandle)member.Parent);
    var name = $"{plugin.GetString(type.Namespace)}.{plugin.GetString(type.Name)}.{plugin.GetString(member.Name)}";
    var shortName = name[(name.LastIndexOf('.', name.LastIndexOf('.') - 1) + 1)..];
    if (!attributes.TryGetValue(name, out var found))
    {
        // Inherited functions and memory fields carry no pattern of their own.
        if (name.StartsWith("FFXIVClientStructs.FFXIV.", StringComparison.Ordinal)) byPosition.Add(shortName.Replace("get_", ""));
        continue;
    }

    if (found.Kind == "VirtualFunctionAttribute")
    {
        byPosition.Add(shortName);
        continue;
    }

    patterns++;
    var matches = Matches(code, found.Pattern);
    Report(matches > 0, $"{shortName}{(matches == 1 ? "" : $": found {matches} times")}");
}

Report(patterns > 0, $"{patterns} functions looked up");
Console.WriteLine($"     can't be checked here, only in game: {string.Join(", ", byPosition.Distinct().Order())}");

// ---- game data ----
Console.WriteLine("\nGame data");
try
{
    var data = new Lumina.GameData(Path.Combine(game, "sqpack"), new() { DefaultExcelLanguage = Lumina.Data.Language.English });
    var items = data.GetExcelSheet<Item>()!;
    Report(items.GetRow(6552) is { StackSize: 1, ItemSearchCategory.RowId: > 0 } wardrobe && wardrobe.Name.ExtractText() == "Manor Wardrobe", "items: names, stack sizes and what can be sold");
    Report(data.GetExcelSheet<EObjName>()!.Any(o => o.Singular.ExtractText().Equals("market board", StringComparison.OrdinalIgnoreCase)), "market boards can be recognised");
    Report(data.GetExcelSheet<World>()!.GetRow(91) is var world && world.Name.ExtractText() == "Balmung" && world.IsPublic && world.DataCenter.Value.Region.RowId > 0, "worlds and their regions");
    Report(data.GetSubrowExcelSheet<GilShopItem>()!.SelectMany(s => s).Count(s => items.GetRowOrDefault(s.Item.RowId)?.PriceMid > 0) > 1000, "NPC shops and their prices");
}
catch (Exception e)
{
    Report(false, $"game data can't be read: {e.Message}");
}

// ---- what other plugins offer ----
Console.WriteLine("\nOther plugins");
foreach (var calls in Strings(plugin).Where(s => Regex.IsMatch(s, @"^(Lifestream|vnavmesh)(\.\w+)+$")).Distinct().Order().GroupBy(s => s.Split('.')[0]))
{
    var folder = Path.Combine(installed, calls.Key);
    var newest = Directory.Exists(folder) ? Directory.GetDirectories(folder).Where(d => File.Exists(Path.Combine(d, $"{calls.Key}.dll"))).MaxBy(d => Version.TryParse(Path.GetFileName(d), out var v) ? v : new Version(0, 0)) : null;
    if (newest == null)
    {
        Console.WriteLine($"     {calls.Key} isn't installed, so its {calls.Count()} calls weren't checked");
        continue;
    }

    using var file = new PEReader(File.OpenRead(Path.Combine(newest, $"{calls.Key}.dll")));
    var other = file.GetMetadataReader();
    var offered = Strings(other).ToHashSet();
    // ECommons plugins mark the method itself instead of naming the call in a string.
    foreach (var method in other.MethodDefinitions.Select(other.GetMethodDefinition))
        if (method.GetCustomAttributes().Any(a => AttributeName(other, other.GetCustomAttribute(a)).StartsWith("EzIPC", StringComparison.Ordinal)))
            offered.Add(other.GetString(method.Name));
    var missing = calls.Select(c => c[(calls.Key.Length + 1)..]).Where(c => !offered.Contains(c) && !offered.Contains($"{calls.Key}.{c}")).ToList();
    Report(missing.Count == 0, $"{calls.Key} {Path.GetFileName(newest)}: {(missing.Count == 0 ? $"all {calls.Count()} calls are there" : $"missing {string.Join(", ", missing)}")}");
}

Console.WriteLine(failures == 0 ? "\nNOTHING BROKEN FOUND" : $"\n{failures} PROBLEMS");
return failures == 0 ? 0 : 1;

static string FullName(MetadataReader reader, TypeDefinition type) => $"{reader.GetString(type.Namespace)}.{reader.GetString(type.Name)}";

static string AttributeName(MetadataReader reader, CustomAttribute attribute)
{
    var parent = attribute.Constructor.Kind == HandleKind.MethodDefinition
        ? reader.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()
        : reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
    return parent.Kind switch
    {
        HandleKind.TypeDefinition => reader.GetString(reader.GetTypeDefinition((TypeDefinitionHandle)parent).Name),
        HandleKind.TypeReference => reader.GetString(reader.GetTypeReference((TypeReferenceHandle)parent).Name),
        _ => "",
    };
}

static IEnumerable<string> Strings(MetadataReader reader)
{
    for (var handle = MetadataTokens.UserStringHandle(0); !(handle = reader.GetNextHandle(handle)).IsNil;)
        yield return reader.GetUserString(handle);
}

static byte[] GameCode(string path)
{
    var file = File.ReadAllBytes(path);
    using var pe = new PEReader(new MemoryStream(file));
    var section = pe.PEHeaders.SectionHeaders.First(s => s.Name == ".text");
    return file[section.PointerToRawData..(section.PointerToRawData + section.SizeOfRawData)];
}

static int Matches(ReadOnlySpan<byte> code, string pattern)
{
    var bytes = pattern.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(b => b.StartsWith('?') ? -1 : Convert.ToInt32(b, 16)).ToArray();
    // Jump from one occurrence of the longest fixed part to the next, which is much faster than trying every position.
    var (start, length) = (0, 0);
    for (int i = 0, from = 0; i <= bytes.Length; i++)
    {
        if (i < bytes.Length && bytes[i] >= 0) continue;
        if (i - from > length) (start, length) = (from, i - from);
        from = i + 1;
    }

    var fixedPart = bytes.Skip(start).Take(length).Select(b => (byte)b).ToArray();
    var count = 0;
    for (var at = 0; ; at++)
    {
        var next = code[at..].IndexOf(fixedPart);
        if (next < 0) return count;
        at += next;
        var begin = at - start;
        if (begin < 0 || begin + bytes.Length > code.Length) continue;
        var same = true;
        for (var i = 0; i < bytes.Length && same; i++) same = bytes[i] < 0 || code[begin + i] == bytes[i];
        if (same) count++;
    }
}
