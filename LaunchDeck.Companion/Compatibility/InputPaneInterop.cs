using System;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.UI.ViewManagement;

namespace LaunchDeck.Companion;

/// <summary>Gives a desktop window its touch keyboard. Newer .NET versions contain this class.</summary>
internal static class InputPaneInterop
{
    public static InputPane GetForWindow(nint window)
    {
        var factory = (IInputPaneInterop)WindowsRuntimeMarshal.GetActivationFactory(typeof(InputPane));
        // IInspectable, which every Windows Runtime object has.
        var id = new Guid("AF86E2E0-B12D-4C6A-9C5A-D7AA65101E90");
        return (InputPane)factory.GetForWindow(window, ref id);
    }

    [ComImport, Guid("75CF2C57-9195-4931-8332-F0B409E916AF"), InterfaceType(ComInterfaceType.InterfaceIsIInspectable)]
    private interface IInputPaneInterop
    {
        [return: MarshalAs(UnmanagedType.IInspectable)]
        object GetForWindow(nint window, ref Guid id);
    }
}
