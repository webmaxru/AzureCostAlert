using System.Text.Json;
using System.IO;
using AzureCostAlert.Models;

namespace AzureCostAlert.Services;

public sealed class SettingsStore
{
    private readonly string _path = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "AzureCostAlert", "settings.json");

    public AppSettings Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                var value = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path));
                if (value is not null && AppSettings.IsValidPollPeriod(value.PollPeriodSeconds))
                    return value;
            }
        }
        catch (JsonException) { }
        catch (IOException) { }
        return new AppSettings();
    }

    public void Save(AppSettings settings)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        File.WriteAllText(_path, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void Clear()
    {
        if (File.Exists(_path))
            File.Delete(_path);
    }
}
