using System;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace TT_Lab.Tools.Install;

// A tool's folder: filled anew next to it (<folder>.installing) and put in its place only once it's all there, the old one kept aside
// (<folder>.old) until then and put back when the new one can't take its place; the marker (.tt-lab-installed: the component, its pin and
// the asset's SHA-256) written last, so a folder with one is a whole install
internal static class ToolFolders
{
    public const string MarkerFileName = ".tt-lab-installed";

    internal sealed record Marker(string Component, string Pin, string? Sha256);

    public static Marker? ReadMarker(string folder)
    {
        var path = Path.Combine(folder, MarkerFileName);
        if (!File.Exists(path))
        {
            return null;
        }

        try
        {
            var json = JObject.Parse(File.ReadAllText(path));
            return json["Component"]?.Type == JTokenType.String && json["Pin"]?.Type == JTokenType.String
                ? new Marker((string)json["Component"]!, (string)json["Pin"]!, json["Sha256"]?.Type == JTokenType.String ? (string)json["Sha256"]! : null)
                : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static void WriteMarker(string folder, Marker marker)
    {
        var json = new JObject { ["Component"] = marker.Component, ["Pin"] = marker.Pin, ["Sha256"] = marker.Sha256 };
        File.WriteAllText(Path.Combine(folder, MarkerFileName), json.ToString(Formatting.Indented));
    }

    // Fills a folder made anew (fill gets its path, which isn't there yet) and puts it where the destination is. Failing, the destination is
    // as it was and nothing of the new folder is left
    public static void Replace(string destination, Action<string> fill)
    {
        destination = Path.TrimEndingDirectorySeparator(Path.GetFullPath(destination));
        var installing = destination + ".installing";
        var old = destination + ".old";
        DeleteTree(installing);
        // An install that stopped between moving the old folder aside and the new one in
        if (Directory.Exists(old))
        {
            if (Directory.Exists(destination))
            {
                DeleteTree(old);
            }
            else
            {
                Directory.Move(old, destination);
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        try
        {
            fill(installing);
            if (!Directory.Exists(installing))
            {
                throw new ToolInstallException($"Nothing was installed into {destination}");
            }
        }
        catch
        {
            DeleteTree(installing);
            throw;
        }

        try
        {
            if (Directory.Exists(destination))
            {
                Directory.Move(destination, old);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            DeleteTree(installing);
            throw new ToolInstallException($"{destination} couldn't be moved aside for the new one: {exception.Message} (is the tool running?)", exception);
        }

        try
        {
            Directory.Move(installing, destination);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            if (Directory.Exists(old) && !Directory.Exists(destination))
            {
                Directory.Move(old, destination);
            }

            DeleteTree(installing);
            throw new ToolInstallException($"The new {destination} couldn't be put in its place: {exception.Message}", exception);
        }

        try
        {
            DeleteTree(old);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.WriteLine($"{old} couldn't be deleted: {exception.Message}", Log.LogType.Warning);
        }
    }

    // Deletes a folder, files an archive made read-only included
    public static void DeleteTree(string folder)
    {
        if (!Directory.Exists(folder))
        {
            return;
        }

        try
        {
            Directory.Delete(folder, true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            MakeDeletable(new DirectoryInfo(folder));
            Directory.Delete(folder, true);
        }
    }

    // Read-only files on Windows, folders without the user's permissions elsewhere (an archive's modes are kept)
    private static void MakeDeletable(DirectoryInfo directory)
    {
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode user = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
            directory.UnixFileMode |= user;
        }

        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry.LinkTarget != null)
            {
                continue;
            }

            if (entry is DirectoryInfo subdirectory)
            {
                MakeDeletable(subdirectory);
            }
            else if (OperatingSystem.IsWindows())
            {
                entry.Attributes = FileAttributes.Normal;
            }
        }
    }
}
