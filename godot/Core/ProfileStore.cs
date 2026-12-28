using System.Text.Json;
using System.Text.Json.Serialization;

namespace FocusPet.Core;

/// <summary>A single local profile, updated by serial transactions. A corrupt or newer save is never reset implicitly.</summary>
public sealed class ProfileStore(string filePath)
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };
    private readonly string _path = Path.GetFullPath(filePath);

    public Profile LoadOrCreate(DateTimeOffset now)
    {
        lock (Gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using var lease = AcquireLease();
            if (File.Exists(_path)) return Read();
            var profile = Profile.Create(now);
            Write(profile);
            return profile;
        }
    }

    public Profile Update(Func<Profile, Profile> transaction)
    {
        ArgumentNullException.ThrowIfNull(transaction);
        lock (Gate)
        {
            using var lease = AcquireLease();
            // Read fresh state under the same lock: callers cannot overwrite a newer wallet with an old snapshot.
            var current = Read();
            var next = transaction(current) ?? throw new InvalidOperationException("Transaction returned null.");
            if (!ReferenceEquals(current, next)) Write(next);
            return next;
        }
    }

    private FileStream AcquireLease() => new(_path + ".lock", FileMode.OpenOrCreate,
        FileAccess.ReadWrite, FileShare.None);

    private Profile Read()
    {
        var bytes = File.ReadAllBytes(_path);
        using var doc = JsonDocument.Parse(bytes);
        if (!doc.RootElement.TryGetProperty("schemaVersion", out var version) ||
            version.ValueKind != JsonValueKind.Number || !version.TryGetInt32(out var schema) ||
            schema != Profile.CurrentSchema)
            throw new InvalidDataException("Unknown or missing save schema; original file preserved.");
        var profile = JsonSerializer.Deserialize<Profile>(bytes, Options)
            ?? throw new InvalidDataException("Empty profile.");
        profile.Validate();
        return profile;
    }

    private void Write(Profile profile)
    {
        profile.Validate();
        var temp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, profile, Options);
                stream.Flush(flushToDisk: true);
            }
            // Same-directory rename publishes all changes together; a failed serialization cannot truncate the prior save.
            File.Move(temp, _path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
