using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace MokLingo.App.Services;

/// <summary>
/// API keys and other secrets, encrypted with Windows DPAPI (CurrentUser scope) and stored in secrets.dat.
/// Only the current Windows user on this machine can decrypt the file.
/// </summary>
public sealed class SecretStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("MokLingo.Secrets.v1");
    private readonly string _path;
    private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

    public SecretStore(string path)
    {
        _path = path;
        Load();
    }

    public int Count => _values.Count;
    public bool Has(string key) => _values.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v);

    /// <summary>Copy of all secrets (used to give the engine a stable snapshot).</summary>
    public IReadOnlyDictionary<string, string> Snapshot() => new Dictionary<string, string>(_values, StringComparer.Ordinal);
    public string Get(string key) => _values.TryGetValue(key, out var v) ? v : "";

    public bool Set(string key, string? value)
    {
        value ??= "";
        if (value.Length == 0) return Remove(key);
        if (_values.TryGetValue(key, out var cur) && cur == value) return false;
        _values[key] = value;
        return true;
    }

    public bool Remove(string key) => _values.Remove(key);

    public bool Clear()
    {
        if (_values.Count == 0) return false;
        _values.Clear();
        return true;
    }

    public void Load()
    {
        _values.Clear();
        try
        {
            if (!File.Exists(_path)) return;
            var encrypted = File.ReadAllBytes(_path);
            var plain = ProtectedData.Unprotect(encrypted, Entropy, DataProtectionScope.CurrentUser);
            var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(plain);
            if (dict is null) return;
            foreach (var kv in dict)
                if (!string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrEmpty(kv.Value))
                    _values[kv.Key] = kv.Value;
        }
        catch
        {
            // Corrupt file or another Windows user's secrets -> start clean.
            _values.Clear();
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(_path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        if (_values.Count == 0)
        {
            if (File.Exists(_path)) File.Delete(_path);
            return;
        }

        var plain = JsonSerializer.SerializeToUtf8Bytes(_values);
        var encrypted = ProtectedData.Protect(plain, Entropy, DataProtectionScope.CurrentUser);
        var tmp = _path + ".tmp";
        File.WriteAllBytes(tmp, encrypted);
        File.Move(tmp, _path, overwrite: true);
    }
}
