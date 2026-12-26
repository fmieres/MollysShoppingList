using System.Numerics;
using Dalamud.Plugin.Ipc.Exceptions;
using AddressTuple = (string Name, int World, int City, int Ward, int PropertyType, int Plot, int Apartment, bool ApartmentSubdivision, bool AliasEnabled, string Alias);

namespace MollysShoppingList.Game;

/// <summary>Calls into Lifestream (worlds, reaching the market board) and vnavmesh (the last few steps).</summary>
public sealed class Travel(RunLog log)
{
    private string lastFailure = "";

    public bool LifestreamAvailable => Call("Lifestream.IsBusy", () => { Get<bool>("Lifestream.IsBusy"); return true; }, quiet: true);
    public bool Busy => Call("Lifestream.IsBusy", () => Get<bool>("Lifestream.IsBusy"), quiet: true);
    public bool NavReady => Call("vnavmesh.Nav.IsReady", () => Get<bool>("vnavmesh.Nav.IsReady"), quiet: true);

    public bool Walking => Call("vnavmesh.Path.IsRunning",
        () => Get<bool>("vnavmesh.Path.IsRunning") || Get<bool>("vnavmesh.SimpleMove.PathfindInProgress"), quiet: true);

    public bool ChangeWorld(string world) => Call($"Lifestream.ChangeWorld({world})",
        () => Plugin.Interface.GetIpcSubscriber<string, bool>("Lifestream.ChangeWorld").InvokeFunc(world));

    /// <summary>Same as typing /li with these arguments.</summary>
    public bool Command(string arguments) => Call($"Lifestream.ExecuteCommand({arguments})",
        () => { Plugin.Interface.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction(arguments); return true; });

    /// <summary>Everything in Lifestream's address book.</summary>
    public List<HouseAddress> Addresses()
    {
        List<HouseAddress> result = [];
        Call("Lifestream.GetAddressBookEntries", () =>
        {
            result = [.. Get<List<AddressTuple>>("Lifestream.GetAddressBookEntries").Select(HouseAddress.FromTuple)];
            return true;
        }, quiet: true);
        return result;
    }

    /// <summary>Whether the character owns a house. Lifestream only knows on the home world; null means unknown.</summary>
    public bool? HasHouse()
    {
        bool? result = null;
        Call("Lifestream.HasPrivateHouse", () => { result = Get<bool?>("Lifestream.HasPrivateHouse"); return true; }, quiet: true);
        return result;
    }

    /// <summary>The address stays out of the log, because people name entries after their friends.</summary>
    public bool GoToAddress(HouseAddress address) => Call("Lifestream.GoToHousingAddress(saved address)",
        () => { Plugin.Interface.GetIpcSubscriber<AddressTuple, object>("Lifestream.GoToHousingAddress").InvokeAction(address.ToTuple()); return true; });

    public bool WalkTo(Vector3 target, float range) => Call($"vnavmesh.PathfindAndMoveCloseTo({target:0.0}, {range})",
        () => Plugin.Interface.GetIpcSubscriber<Vector3, bool, float, bool>("vnavmesh.SimpleMove.PathfindAndMoveCloseTo").InvokeFunc(target, false, range));

    /// <summary>Stops both plugins from moving the character.</summary>
    public void Halt()
    {
        Call("Lifestream.Abort", () => { Plugin.Interface.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction(); return true; });
        StopWalking();
    }

    public void StopWalking() => Call("vnavmesh.Path.Stop",
        () => { Plugin.Interface.GetIpcSubscriber<object>("vnavmesh.Path.Stop").InvokeAction(); return true; }, quiet: true);

    private static T Get<T>(string name) => Plugin.Interface.GetIpcSubscriber<T>(name).InvokeFunc();

    /// <summary>One of these failing must never keep the others, or the rest of a stop, from running.</summary>
    private bool Call(string what, Func<bool> call, bool quiet = false)
    {
        try
        {
            var result = call();
            if (!quiet) log.Write($"ipc {what} -> {result}");
            return result;
        }
        catch (Exception e)
        {
            var failure = $"ipc {what} failed: {(e is IpcError ? e.Message : e.ToString())}";
            if (!quiet || failure != lastFailure) log.Write(failure);
            lastFailure = failure;
            return false;
        }
    }
}
