using System.Text.Json;

namespace SnapIt.Internal;

/// <summary>A test project that the process ran, as one of its target frameworks.</summary>
/// <param name="Directory">The project directory.</param>
/// <param name="TargetFramework">The target framework of this build; empty when the build did not give it.</param>
/// <param name="TargetFrameworks">Every target framework of the project. The tool needs a record of each one.</param>
internal readonly record struct TrackedProject(string Directory, string TargetFramework, IReadOnlyList<string> TargetFrameworks);

/// <summary>A <c>Snap</c> call of a test project, as far as its file name is known at compile time.</summary>
/// <param name="Directory">The snapshot directory of the call.</param>
/// <param name="Name">The start of the file name: <c>{ClassName}.{MethodName}</c> or the constant of <c>WithName</c>, with a constant case name when the call has one.</param>
internal readonly record struct TrackedCallSite(string Directory, string Name);

/// <summary>A snapshot that a tracked test run compared.</summary>
/// <param name="Name">The file name without <c>.expected</c> and the extension.</param>
/// <param name="BaseName"><paramref name="Name"/> without the parts of the <c>Per...</c> options.</param>
/// <param name="Extension">The extension with its dot.</param>
internal readonly record struct TrackedSnapshot(
    string Directory,
    string Name,
    string BaseName,
    string Extension,
    bool PerTargetFramework = false,
    bool PerOperatingSystem = false,
    bool PerArchitecture = false);

/// <summary>
/// What one test process with <c>--snapit-track</c> used (design.md §8). The process writes it to
/// its output directory, and <c>snapit orphans</c> reads it. The tool compiles this file into
/// itself, so both sides have one format.
/// </summary>
internal sealed record TrackingManifest(
    IReadOnlyList<TrackedProject> Projects,
    IReadOnlyList<TrackedCallSite> CallSites,
    IReadOnlyList<TrackedSnapshot> Snapshots)
{
    /// <summary>Changes with the format. The tool stops on a version that it does not know.</summary>
    public const int Version = 1;

    /// <summary>The directory in the output directory of the test project that holds the file.</summary>
    public const string DirectoryName = "snapit";

    public const string FileName = "tracked.json";

    public void Write(Stream stream)
    {
        using Utf8JsonWriter writer = new(stream, new JsonWriterOptions { Indented = true });
        writer.WriteStartObject();
        writer.WriteNumber("version", Version);

        writer.WriteStartArray("projects");
        foreach (TrackedProject project in Projects)
        {
            writer.WriteStartObject();
            writer.WriteString("directory", project.Directory);
            writer.WriteString("targetFramework", project.TargetFramework);
            writer.WriteStartArray("targetFrameworks");
            foreach (string targetFramework in project.TargetFrameworks)
            {
                writer.WriteStringValue(targetFramework);
            }

            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartArray("callSites");
        foreach (TrackedCallSite callSite in CallSites)
        {
            writer.WriteStartObject();
            writer.WriteString("directory", callSite.Directory);
            writer.WriteString("name", callSite.Name);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        writer.WriteStartArray("snapshots");
        foreach (TrackedSnapshot snapshot in Snapshots)
        {
            writer.WriteStartObject();
            writer.WriteString("directory", snapshot.Directory);
            writer.WriteString("name", snapshot.Name);
            writer.WriteString("baseName", snapshot.BaseName);
            writer.WriteString("extension", snapshot.Extension);
            writer.WriteBoolean("perTargetFramework", snapshot.PerTargetFramework);
            writer.WriteBoolean("perOperatingSystem", snapshot.PerOperatingSystem);
            writer.WriteBoolean("perArchitecture", snapshot.PerArchitecture);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    /// <exception cref="InvalidDataException">The content is not a tracking file of this version.</exception>
    public static TrackingManifest Read(byte[] json)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(json);
            JsonElement root = document.RootElement;
            int version = root.GetProperty("version").GetInt32();
            if (version != Version)
            {
                throw new InvalidDataException($"it has version {version}, and this tool reads version {Version}. Use the same version of SnapIt and SnapIt.Tool.");
            }

            return new TrackingManifest(
                [.. root.GetProperty("projects").EnumerateArray().Select(static e => new TrackedProject(
                    Text(e, "directory"),
                    Text(e, "targetFramework"),
                    [.. e.GetProperty("targetFrameworks").EnumerateArray().Select(static t => Text(t))]))],
                [.. root.GetProperty("callSites").EnumerateArray().Select(static e => new TrackedCallSite(Text(e, "directory"), Text(e, "name")))],
                [.. root.GetProperty("snapshots").EnumerateArray().Select(static e => new TrackedSnapshot(
                    Text(e, "directory"),
                    Text(e, "name"),
                    Text(e, "baseName"),
                    Text(e, "extension"),
                    e.GetProperty("perTargetFramework").GetBoolean(),
                    e.GetProperty("perOperatingSystem").GetBoolean(),
                    e.GetProperty("perArchitecture").GetBoolean()))]);
        }
        catch (Exception exception) when (exception is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException("it is not a tracking file of SnapIt.", exception);
        }
    }

    private static string Text(JsonElement element, string property) => Text(element.GetProperty(property));

    private static string Text(JsonElement element) =>
        element.GetString() ?? throw new InvalidOperationException("A text value is null.");
}
