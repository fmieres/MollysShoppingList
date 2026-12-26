using Lumina.Excel.Sheets;
using AddressTuple = (string Name, int World, int City, int Ward, int PropertyType, int Plot, int Apartment, bool ApartmentSubdivision, bool AliasEnabled, string Alias);

namespace MollysShoppingList.Game;

/// <summary>
/// An address Lifestream can travel to: one the user typed in, or a copy of one from its address book, which still
/// works if it's removed there.
/// </summary>
[Serializable]
public sealed record HouseAddress
{
    public const int Wards = 30;
    public const int Plots = 60;

    /// <summary>Lifestream numbers the districts by the aetheryte that leads to them.</summary>
    internal static readonly (int City, string Name)[] Districts =
        [(8, "Mist"), (2, "Lavender Beds"), (9, "Goblet"), (111, "Shirogane"), (70, "Empyreum")];

    public string Name { get; set; } = "";
    public int World { get; set; }
    public int City { get; set; }
    public int Ward { get; set; }
    public int PropertyType { get; set; }
    public int Plot { get; set; }
    public int Apartment { get; set; }
    public bool ApartmentSubdivision { get; set; }
    public bool AliasEnabled { get; set; }
    public string Alias { get; set; } = "";

    [Newtonsoft.Json.JsonIgnore] public bool IsApartment => PropertyType != 0;

    /// <summary>What the dropdown shows, and so also what typing in it searches.</summary>
    public string Describe()
    {
        var world = Plugin.Data.GetExcelSheet<World>().GetRowOrDefault((uint)World)?.Name.ExtractText() ?? "Unknown world";
        var district = Array.Find(Districts, d => d.City == City).Name ?? "Unknown district";
        var door = !IsApartment ? $"P{Plot}" : $"{(ApartmentSubdivision ? "subdivision " : "")}apartment {Apartment}";
        var address = $"{world}, {district} W{Ward} {door}";
        return string.IsNullOrWhiteSpace(Name) ? address : $"{Name} ({address})";
    }

    internal static HouseAddress FromTuple(AddressTuple t) => new()
    {
        Name = t.Name ?? "",
        World = t.World,
        City = t.City,
        Ward = t.Ward,
        PropertyType = t.PropertyType,
        Plot = t.Plot,
        Apartment = t.Apartment,
        ApartmentSubdivision = t.ApartmentSubdivision,
        AliasEnabled = t.AliasEnabled,
        Alias = t.Alias ?? "",
    };

    internal AddressTuple ToTuple() => (Name, World, City, Ward, PropertyType, Plot, Apartment, ApartmentSubdivision, AliasEnabled, Alias);
}
