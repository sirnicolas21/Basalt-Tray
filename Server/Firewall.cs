using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;

// Windows Firewall has to let the network reach Basalt's port. Looking at the rule needs no rights,
// adding it does: Windows asks the user.
static class Firewall
{
    const string Rule = "Basalt LAN";

    // True when the rule is there, is on, and lets this port in.
    public static bool Open(int port)
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
            dynamic rule = policy.Rules.Item(Rule);
            if (!(bool)rule.Enabled || (int)rule.Direction != 1 || (int)rule.Action != 1) return false;      // in, allow
            string ports = (string)rule.LocalPorts ?? "";
            return ports == "*" || Array.IndexOf(ports.Split(','), port.ToString()) >= 0;
        }
        catch (Exception) { return false; }     // there is no such rule, or the firewall does not answer
    }

    // What adds the rule, replacing an older one: devices on the same network may reach the port.
    public static string Command(int port)
    {
        string netsh = "\"" + Path.Combine(Environment.SystemDirectory, "netsh.exe") + "\" advfirewall firewall ";
        return "/c \"" + netsh + "delete rule name=\"" + Rule + "\" & " + netsh + "add rule name=\"" + Rule
            + "\" dir=in action=allow protocol=TCP localport=" + port + " remoteip=localsubnet\"";
    }

    // False when the user said no to Windows, or the rule is still not there.
    public static bool Add(int port)
    {
        try
        {
            var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), Command(port))
                { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden };
            using (Process p = Process.Start(info)) if (p != null) p.WaitForExit(20000);
        }
        catch (Win32Exception) { return false; }
        return Open(port);
    }
}
