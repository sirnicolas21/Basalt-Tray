using System; using System.IO;
static class P { static int Main(string[] a) { Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true }); Console.WriteLine("stand-in uv: " + string.Join(" ", a)); Directory.CreateDirectory(".venv");
    // For a Basalt under Program Files: the Python comes into its folder, and nothing of the user's is used.
    string python = Environment.GetEnvironmentVariable("UV_PYTHON_INSTALL_DIR");
    if (python != null) { python += "\\stand-in"; Directory.CreateDirectory(python); File.WriteAllText(".venv\\pyvenv.cfg", "home = " + python + "\r\nversion = 3\r\n"); File.WriteAllText(Environment.GetEnvironmentVariable("UV_CACHE_DIR") + "\\x", "");
        foreach (string v in new[] { "PATH", "TEMP", "UV_PYTHON_PREFERENCE", "UV_LINK_MODE", "UV_NO_CONFIG", "UV_PYTHON_DOWNLOADS", "UV_INDEX_URL", "PYTHONPATH" }) Console.WriteLine(v + "=" + Environment.GetEnvironmentVariable(v)); }
    return 0; } }
