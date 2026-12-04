// ============================================================
//  SecretStore.cs
//
//  SqlCatalog's passwords: name -> encrypted value, kept in
//  %APPDATA%\SqlCatalog\secrets.json on each machine. Names are
//  visible in the file; values are DPAPI blobs, so the file means
//  nothing on another machine or under another Windows user. It is
//  never put in Git or in an update package.
//
//    {
//      "AdsProd.Password": { "Scope": "CurrentUser", "Value": "AQAAANCMnd8B...", "UpdatedUtc": "..." }
//    }
//
//  Same format as SqlDance's secrets.json (which this replaces for
//  SQL passwords), so entries can be moved over as they are.
//
//  2026-12-04  LDB/Claude - Original (from SqlDance.Core/Security/SecretStore.cs)
// ============================================================

using System.Runtime.Versioning;
using System.Text.Json;

namespace SqlCatalog;

[SupportedOSPlatform("windows")]
public sealed class SecretStore
{
    private Dictionary<string, SecretEntry> _entries = new(StringComparer.OrdinalIgnoreCase);

    public SecretStore(string file)
    {
        File = file;
        Reload();
    }

    /// <summary>The secrets.json this store reads and writes.</summary>
    public string File { get; }

    public IReadOnlyList<string> Names => _entries.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    public SecretEntry? Entry(string name) => _entries.TryGetValue(name.Trim(), out var e) ? e : null;

    private DateTime _readStamp;

    public void Reload()
    {
        _entries = new(StringComparer.OrdinalIgnoreCase);
        _readStamp = System.IO.File.Exists(File) ? System.IO.File.GetLastWriteTimeUtc(File) : DateTime.MinValue;
        if (!System.IO.File.Exists(File)) return;
        var data = JsonSerializer.Deserialize<Dictionary<string, SecretEntry>>(System.IO.File.ReadAllText(File), CatalogJson.Options);
        if (data != null)
            _entries = new(data, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Re-reads the file if it changed since it was read (e.g. the SqlCatalog editor set a password).</summary>
    public void ReloadIfChanged()
    {
        var now = System.IO.File.Exists(File) ? System.IO.File.GetLastWriteTimeUtc(File) : DateTime.MinValue;
        if (now != _readStamp) Reload();
    }

    public bool Has(string name) => !string.IsNullOrWhiteSpace(name) && _entries.ContainsKey(name.Trim());

    /// <summary>The decrypted value; throws with a message that says how to set it.</summary>
    public string Get(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("A password name is required but the settings leave it blank.");
        if (!_entries.TryGetValue(name.Trim(), out var e))
            throw new KeyNotFoundException(
                $"The password '{name}' is not set on this machine. Set it in SqlCatalog (Passwords tab, or Edit on the SQL instance).");
        return Dpapi.Unprotect(e.Value);
    }

    /// <summary>The decrypted value, or null if missing or it cannot be decrypted here.</summary>
    public string? TryGet(string name)
    {
        try { return Has(name) ? Get(name) : null; }
        catch { return null; }
    }

    /// <summary>True when the value is there and this Windows user on this machine can decrypt it.</summary>
    public bool CanRead(string name) => TryGet(name) != null;

    public void Set(string name, string value, SecretScope scope = SecretScope.CurrentUser)
    {
        ReloadIfChanged();                  // another app may have changed the file: keep its changes
        _entries[name.Trim()] = new SecretEntry
        {
            Scope = scope,
            Value = Dpapi.Protect(value, scope),
            UpdatedUtc = DateTime.UtcNow
        };
        Save();
    }

    /// <summary>Adds an entry as it is (already encrypted for this machine), e.g. moved from SqlDance's secrets.json.</summary>
    public void AddEncrypted(string name, SecretEntry entry)
    {
        ReloadIfChanged();
        _entries[name.Trim()] = new SecretEntry { Scope = entry.Scope, Value = entry.Value, UpdatedUtc = entry.UpdatedUtc };
        Save();
    }

    public bool Remove(string name)
    {
        ReloadIfChanged();
        bool removed = _entries.Remove(name.Trim());
        if (removed) Save();
        return removed;
    }

    /// <summary>Gives a password a new name (used when a SQL instance is renamed).</summary>
    public bool Rename(string oldName, string newName)
    {
        ReloadIfChanged();
        if (!_entries.TryGetValue(oldName.Trim(), out var e) || _entries.ContainsKey(newName.Trim())) return false;
        _entries.Remove(oldName.Trim());
        _entries[newName.Trim()] = e;
        Save();
        return true;
    }

    private void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(File)!);
        CatalogJson.WriteAtomically(File, JsonSerializer.Serialize(_entries, CatalogJson.WriteOptions));
        _readStamp = System.IO.File.GetLastWriteTimeUtc(File);
    }
}
