using System; using System.Collections.Generic; using System.Linq; using System.Reflection; using System.Reflection.Emit;
// What the terminal's own parts call outside of themselves, read from their compiled code. What a shell shows, and what is typed there, is
// nobody else's: no part of the terminal writes a file, reaches the network or the clipboard, or starts a program other than the shell.
// Who adds such a call on purpose adds it to the list here too, and to what the README says about it.
static class CodeChecks
{
    const BindingFlags F = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
    static readonly Dictionary<short, OpCode> codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static).Select(f => (OpCode)f.GetValue(null)).ToDictionary(o => o.Value);

    // A class with the ones inside it, also those that the compiler makes for a lambda.
    static IEnumerable<Type> With(Type t) { return new[] { t }.Concat(t.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic).SelectMany(With)); }
    // What one method calls, makes or hands on as a delegate.
    static IEnumerable<MethodBase> Calls(MethodBase m)
    {
        MethodBody body = m.GetMethodBody(); if (body == null) yield break;
        byte[] il = body.GetILAsByteArray(); Type[] of = m.DeclaringType.IsGenericType ? m.DeclaringType.GetGenericArguments() : null, own = m.IsGenericMethod ? m.GetGenericArguments() : null;
        for (int i = 0; i < il.Length; )
        {
            OpCode op = codes[il[i] == 0xFE ? (short)(0xFE00 | il[i + 1]) : il[i]]; i += op.Size;
            if (op.OperandType == OperandType.InlineMethod) yield return m.Module.ResolveMethod(BitConverter.ToInt32(il, i), of, own);
            switch (op.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: i += 1; break;
                case OperandType.InlineVar: i += 2; break;
                case OperandType.InlineI8: case OperandType.InlineR: i += 8; break;
                case OperandType.InlineSwitch: i += 4 + 4 * BitConverter.ToInt32(il, i); break;
                default: i += 4; break;
            }
        }
    }
    public static IEnumerable<MethodBase> All(Type t) { return With(t).SelectMany(x => x.GetMethods(F).Cast<MethodBase>().Concat(x.GetConstructors(F))).SelectMany(Calls); }

    // A call that leaves the program, or leaves the terminal for another part of it. What time it is and which thread runs is none.
    static readonly Type[] parts = { typeof(TermSession), typeof(TermScreen), typeof(TermBlock), typeof(TermCell), typeof(Commands), typeof(Ui.TermView) };
    static bool Leaves(MethodBase m)
    {
        Type t = m.DeclaringType; while (t.IsNested) t = t.DeclaringType;
        if (t.Assembly == typeof(CodeChecks).Assembly) return Array.IndexOf(parts, t) < 0 && !t.Name.StartsWith("<");
        string n = t.Namespace ?? ""; if (t.Name == "Stopwatch" || m.Name == "get_TickCount64" || m.Name == "get_CurrentManagedThreadId") return false;
        return new[] { "System.IO", "System.Net", "Microsoft.", "System.Diagnostics", "System.Security.AccessControl", "System.Windows.Forms" }.Any(n.StartsWith) || new[] { "Clipboard", "Console", "Environment", "AppContext", "Activator", "Assembly" }.Contains(t.Name);
    }
    static string Name(MethodBase m) { return m.DeclaringType.Name + "." + m.Name; }
    static string[] Out(params Type[] of) { return of.SelectMany(All).Where(Leaves).Select(Name).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToArray(); }
    static void Only(string what, string known, params Type[] of)
    {
        string[] seen = Out(of), listed = known.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        T.Check(what, seen.SequenceEqual(listed.OrderBy(n => n, StringComparer.Ordinal)), "new: " + string.Join(" ", seen.Except(listed)) + ", gone: " + string.Join(" ", listed.Except(seen)));
    }

    public static void Run()
    {
        Only("what a shell shows, its commands and their warnings call nothing outside of the terminal: no file, no network, no clipboard", "", typeof(TermScreen), typeof(TermBlock), typeof(TermCell), typeof(Commands));
        Only("the box reaches the clipboard in its two places, for Copy and Paste, and nothing else but the colours", "Clipboard.GetText Clipboard.SetText Shell.get_Dark", typeof(Ui.TermView));
        Only("the shell's part starts the shell, reads and writes its two pipes and ends it, and does nothing else", "Directory.Exists Environment.GetFolderPath Environment.get_IsPrivilegedProcess Environment.get_OSVersion Environment.get_SystemDirectory FileStream..ctor Path.Combine "
            + "Native.CloseHandle Native.ForeignKeys Native.HeedCtrlC Native.KillOnCloseJob Native.TerminateJobObject Pty.ClosePseudoConsole Pty.CreateEnvironmentBlock Pty.CreatePipe Pty.CreateProcessW Pty.CreatePseudoConsole Pty.DeleteProcThreadAttributeList "
            + "Pty.DestroyEnvironmentBlock Pty.InitializeProcThreadAttributeList Pty.ResizePseudoConsole Pty.UpdateProcThreadAttribute SafeWaitHandle..ctor Stream.Dispose Stream.Flush Stream.Read Stream.Write", typeof(TermSession));
        T.Check("        its two streams are made of the pipes, and not of a file's name", All(typeof(TermSession)).Where(m => m.DeclaringType == typeof(System.IO.FileStream) && m.IsConstructor).All(m => m.GetParameters()[0].ParameterType == typeof(Microsoft.Win32.SafeHandles.SafeFileHandle)));
        T.Check("        a start asks Windows itself whether this program has administrator rights, which nothing for the tests can take away", Calls(typeof(TermSession).GetMethod("Start", F)).Any(m => Name(m) == "Environment.get_IsPrivilegedProcess"));
    }
}
