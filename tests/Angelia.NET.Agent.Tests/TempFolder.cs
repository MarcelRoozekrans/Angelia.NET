namespace Angelia.NET.Agent.Tests;

/// <summary>A folder of its own for one test, with a stand-in for the <c>claude</c> command.</summary>
internal sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Root = Directory.CreateTempSubdirectory("angelia-agent-").FullName;
        Work = Directory.CreateDirectory(Path.Combine(Root, "work")).FullName;
        Claude = Write("claude", "#!/bin/sh\n");
        File.SetUnixFileMode(Claude, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    public string Root { get; }

    public string Work { get; }

    public string Claude { get; }

    public string Write(string name, string text)
    {
        var path = Path.Combine(Root, name);
        File.WriteAllText(path, text);
        return path;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
