using System.Globalization;
using System.Runtime.CompilerServices;

// Runs before the Main of a test: it asks nobody on the internet unless it names a stand-in, and speaks English also on a Greek Windows.
// Nor does it ask Windows for administrator rights, or stop a Basalt service that this PC has, or take the PrintScreen key.
static class Alone
{
    [ModuleInitializer] internal static void Begin()
    {
        const string nobody = "http://127.0.0.1:9/";
        Updater.Releases = Catalog.Source = Tools.UvRelease = ModelPack.Host = Ear.Releases = nobody;
        Settings.FirstShot = ""; ShotPage.Snips = () => false;
        Place.Begin = (exe, words) => null; Place.Run = (exe, words) => -1; Place.Start = (exe, words) => { }; Service.Halt = root => { };
        CultureInfo.CurrentUICulture = CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.GetCultureInfo("en-US");
    }
}
