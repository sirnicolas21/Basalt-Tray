using System; using System.IO;
static class P { static int Main(string[] a) { Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), new System.Text.UTF8Encoding(false)) { AutoFlush = true }); Console.WriteLine("stand-in uv: " + string.Join(" ", a)); Directory.CreateDirectory(".venv"); return 0; } }
