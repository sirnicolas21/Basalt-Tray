using System.Globalization;
using System.Runtime.CompilerServices;

// Runs before the Main of a test: it asks nobody on the internet unless it names a stand-in, and speaks English also on a Greek Windows.
static class Alone
{
    [ModuleInitializer] internal static void Begin()
    {
        const string nobody = "http://127.0.0.1:9/";
        Updater.Releases = Catalog.Source = Tools.UvRelease = ModelPack.Host = nobody;
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
    }
}
