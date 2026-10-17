using MatBiz.Sdk.Security;
using MatBiz.Web.Data.Entities;

namespace MatBiz.Web.Layout;

/// <summary>The German words for the enums of the platform.</summary>
public static class Labels
{
    public static string Of(PlatformRole role) => role switch
    {
        PlatformRole.Admin => "Administrator",
        PlatformRole.User => "Benutzer",
        _ => "Anonym",
    };

    public static string Of(PluginKind kind) => kind == PluginKind.Assembly ? "Backend/UI (Assembly)" : "Integration (Remote)";

    public static string Of(PluginState state) => state switch
    {
        PluginState.Installed => "Installiert",
        PluginState.Enabled => "Aktiv",
        PluginState.Disabled => "Deaktiviert",
        _ => "Fehler",
    };

    public static string Tone(PluginState state) => state switch
    {
        PluginState.Enabled => "ok",
        PluginState.Failed => "error",
        PluginState.Disabled => "plain",
        _ => "info",
    };

    public static string Of(DeliveryState state) => state switch
    {
        DeliveryState.Pending => "Wartet",
        DeliveryState.Delivered => "Zugestellt",
        _ => "Fehlgeschlagen",
    };

    public static string Tone(DeliveryState state) => state switch
    {
        DeliveryState.Delivered => "ok",
        DeliveryState.Failed => "error",
        _ => "info",
    };
}
