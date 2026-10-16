using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using SDFormatterPro.Models;

namespace SDFormatterPro.Services;

public interface IAppSettingsService
{
    AppSettings CurrentSettings { get; }
    void Save();
}

public class AppSettingsService : IAppSettingsService
{
    private readonly string _settingsFilePath;
    public AppSettings CurrentSettings { get; private set; }

    public AppSettingsService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appDir = Path.Combine(localAppData, "SDFormatterPro");
        Directory.CreateDirectory(appDir);
        _settingsFilePath = Path.Combine(appDir, "settings.json");
        CurrentSettings = LoadSettings();
    }

    private AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsFilePath))
            {
                string json = File.ReadAllText(_settingsFilePath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json);
                if (settings != null) return settings;
            }
        }
        catch
        {
            // fallback to default
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(CurrentSettings, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_settingsFilePath, json);
        }
        catch
        {
            // ignore
        }
    }
}

public interface IHistoryService
{
    IReadOnlyList<HistoryEntry> GetHistory();
    void AddEntry(HistoryEntry entry);
    void Clear();
}

public class HistoryService : IHistoryService
{
    private readonly string _historyFilePath;
    private readonly List<HistoryEntry> _entries = new();
    private readonly object _lockObj = new();

    public HistoryService()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string appDir = Path.Combine(localAppData, "SDFormatterPro");
        Directory.CreateDirectory(appDir);
        _historyFilePath = Path.Combine(appDir, "history.json");
        Load();
    }

    public IReadOnlyList<HistoryEntry> GetHistory()
    {
        lock (_lockObj)
        {
            return _entries.ToArray();
        }
    }

    public void AddEntry(HistoryEntry entry)
    {
        lock (_lockObj)
        {
            _entries.Insert(0, entry);
            if (_entries.Count > 500)
            {
                _entries.RemoveAt(_entries.Count - 1);
            }
            Save();
        }
    }

    public void Clear()
    {
        lock (_lockObj)
        {
            _entries.Clear();
            Save();
        }
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_historyFilePath))
            {
                string json = File.ReadAllText(_historyFilePath);
                var list = JsonSerializer.Deserialize<List<HistoryEntry>>(json);
                if (list != null)
                {
                    _entries.AddRange(list);
                }
            }
        }
        catch
        {
            // ignore
        }
    }

    private void Save()
    {
        try
        {
            string json = JsonSerializer.Serialize(_entries, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(_historyFilePath, json);
        }
        catch
        {
            // ignore
        }
    }
}
