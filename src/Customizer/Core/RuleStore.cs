using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Customizer.Core;

public sealed class AppSettings
{
    public bool EngineEnabled { get; set; } = true;
    public int ScanIntervalMs { get; set; } = 1500;
    public bool CloseToTray { get; set; } = true;
    public bool StartMinimized { get; set; }
    /// <summary>Write measurement details of every painted patch to the log (for troubleshooting).</summary>
    public bool DebugLog { get; set; }
    /// <summary>Program names or window class names that are never touched (wildcards allowed).</summary>
    public List<string> Exclusions { get; set; } = new();
}

/// <summary>Holds rules and settings; saves them as JSON next to the program (portable), or in LocalAppData if that is read-only.</summary>
public sealed class RuleStore
{
    static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    readonly object gate = new();
    List<Rule> rules = new();

    public string DataDir { get; }
    public AppSettings Settings { get; private set; } = new();
    public event Action? Changed;

    public RuleStore(string? dataDir = null)
    {
        DataDir = dataDir ?? PickDataDir();
        Directory.CreateDirectory(DataDir);
    }

    static string PickDataDir()
    {
        var exeDir = AppContext.BaseDirectory;
        try
        {
            var probe = Path.Combine(exeDir, ".write-test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return exeDir;
        }
        catch
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Customizer2");
        }
    }

    string RulesPath => Path.Combine(DataDir, "rules.json");
    string SettingsPath => Path.Combine(DataDir, "settings.json");

    public void Load()
    {
        lock (gate)
        {
            if (File.Exists(RulesPath))
            {
                try { rules = JsonSerializer.Deserialize<List<Rule>>(File.ReadAllText(RulesPath), Json) ?? new(); }
                catch
                {
                    // Keep a copy so a later save can't destroy the user's rules.
                    File.Copy(RulesPath, RulesPath + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}", true);
                    throw;
                }
            }
            if (File.Exists(SettingsPath))
            {
                try { Settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(SettingsPath), Json) ?? new(); }
                catch { Settings = new(); }
            }
        }
        Changed?.Invoke();
    }

    public void Save()
    {
        lock (gate)
        {
            WriteAtomic(RulesPath, JsonSerializer.Serialize(rules.Where(r => !r.SessionOnly).ToList(), Json));
            WriteAtomic(SettingsPath, JsonSerializer.Serialize(Settings, Json));
        }
    }

    static void WriteAtomic(string path, string content)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, content);
        File.Move(tmp, path, true);
    }

    public List<Rule> Snapshot()
    {
        lock (gate) return rules.Select(r => r.Clone()).ToList();
    }

    public void Add(Rule r)
    {
        lock (gate) rules.Add(r);
        Persist();
    }

    public void Replace(Rule r)
    {
        lock (gate)
        {
            int i = rules.FindIndex(x => x.Id == r.Id);
            if (i >= 0) rules[i] = r; else rules.Add(r);
        }
        Persist();
    }

    public void Remove(string id)
    {
        lock (gate) rules.RemoveAll(r => r.Id == id);
        Persist();
    }

    public void SetEnabled(string id, bool enabled)
    {
        lock (gate)
        {
            var r = rules.Find(x => x.Id == id);
            if (r == null || r.Enabled == enabled) return;
            r.Enabled = enabled;
        }
        Persist();
    }

    public void Persist()
    {
        Save();
        Changed?.Invoke();
    }
}
