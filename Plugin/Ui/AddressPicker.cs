using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using MollysShoppingList.Game;
using RebornMaterial;

namespace MollysShoppingList.Ui;

/// <summary>Chooses the address to finish at: one of the user's own, or one from Lifestream's address book.</summary>
internal sealed class AddressPicker(Configuration config, Runner runner)
{
    private static readonly string[] DistrictNames = [.. HouseAddress.Districts.Select(d => d.Name)];
    private static readonly string[] PropertyTypes = ["House", "Apartment", "Apartment in subdivision"];

    private List<(HouseAddress Address, string Label)> addresses = [];
    private DateTime addressesRead;
    private List<(uint Id, string Name)> worlds = [];
    /// <summary>The address being filled in, while the form is open.</summary>
    private HouseAddress? draft;

    public void Draw()
    {
        if (DateTime.UtcNow - addressesRead > TimeSpan.FromSeconds(5)) ReadAddresses();

        var choice = addresses.FindIndex(a => a.Address == config.FinishAddress);
        // An address that was changed or removed in Lifestream still works, so it is still shown.
        var fallback = config.FinishAddress?.Describe() ?? (addresses.Count == 0 ? "No addresses yet" : "Choose an address");
        if (M3Widgets.Combo("##address", ref choice, addresses.Count, i => addresses[i].Label, ImGui.GetContentRegionAvail().X, fallback, search: true, enabled: !runner.Busy,
                tooltip: "Your own addresses, then your Lifestream address book. Type to search by name, world or district."))
        {
            config.FinishAddress = addresses[choice].Address;
            runner.Save();
        }

        if (draft != null)
        {
            DrawForm(draft);
            return;
        }

        if (M3Widgets.Button("##new_address", "Add an address", M3ButtonStyle.Outlined, FontAwesomeIcon.Plus, enabled: !runner.Busy)) OpenForm();
        // Only our own can be removed here; the rest belong to Lifestream.
        if (config.FinishAddress is not { } chosen || !config.CustomAddresses.Contains(chosen)) return;
        ImGui.SameLine();
        if (!M3Widgets.Button("##remove_address", "Remove this address", M3ButtonStyle.Text, FontAwesomeIcon.Trash, enabled: !runner.Busy)) return;
        config.CustomAddresses.Remove(chosen);
        config.FinishAddress = null;
        Saved();
    }

    private void OpenForm()
    {
        var home = Plugin.Player.IsLoaded ? Plugin.Player.HomeWorld.RowId : 0;
        worlds = GameItems.WorldsNear(home);
        if (worlds.Count == 0)
        {
            M3Snackbar.Show("Log in first, so the list of worlds is known.", severity: M3Severity.Error);
            return;
        }

        draft = new HouseAddress { World = (int)home, City = HouseAddress.Districts[0].City, Ward = 1, Plot = 1, Apartment = 1 };
    }

    private void DrawForm(HouseAddress address)
    {
        ImGui.Dummy(new Vector2(0, M3.Space2));
        M3Widgets.SectionLabel("New address");
        M3Text.Draw("Saved in Molly's list only, not in Lifestream.", M3TextStyle.Muted, true);

        var name = address.Name;
        if (M3Widgets.RowText("Name", ref name, "Optional", maxLength: 60)) address.Name = name;

        var world = worlds.FindIndex(w => w.Id == address.World);
        if (M3Widgets.RowCombo("World", ref world, worlds.Count, i => worlds[i].Name, search: true)) address.World = (int)worlds[world].Id;

        var district = Array.FindIndex(HouseAddress.Districts, d => d.City == address.City);
        if (M3Widgets.RowCombo("District", ref district, DistrictNames)) address.City = HouseAddress.Districts[district].City;

        var ward = address.Ward;
        if (M3Widgets.RowNumber("Ward", ref ward, min: 1, max: HouseAddress.Wards)) address.Ward = Math.Clamp(ward, 1, HouseAddress.Wards);

        var type = !address.IsApartment ? 0 : address.ApartmentSubdivision ? 2 : 1;
        if (M3Widgets.RowCombo("Type", ref type, PropertyTypes))
        {
            address.PropertyType = type == 0 ? 0 : 1;
            address.ApartmentSubdivision = type == 2;
        }

        if (address.IsApartment)
        {
            var apartment = address.Apartment;
            if (M3Widgets.RowNumber("Apartment number", ref apartment, min: 1, max: 999)) address.Apartment = Math.Clamp(apartment, 1, 999);
        }
        else
        {
            var plot = address.Plot;
            if (M3Widgets.RowNumber("Plot", ref plot, min: 1, max: HouseAddress.Plots)) address.Plot = Math.Clamp(plot, 1, HouseAddress.Plots);
        }

        if (M3Widgets.Button("##save_address", "Save address", M3ButtonStyle.Filled, FontAwesomeIcon.Check, enabled: !runner.Busy))
        {
            var done = address with { Name = address.Name.Trim() };
            if (!config.CustomAddresses.Contains(done)) config.CustomAddresses.Add(done);
            config.FinishAddress = done;
            draft = null;
            Saved();
        }

        ImGui.SameLine();
        if (M3Widgets.Button("##cancel_address", "Cancel", M3ButtonStyle.Text)) draft = null;
    }

    private void Saved()
    {
        runner.Save();
        ReadAddresses();
    }

    private void ReadAddresses()
    {
        addresses = [.. config.CustomAddresses.Concat(runner.Addresses()).Distinct().Select(a => (a, a.Describe()))];
        addressesRead = DateTime.UtcNow;
    }
}
