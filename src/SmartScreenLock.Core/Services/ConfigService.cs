using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using SmartScreenLock.Core.Models;

namespace SmartScreenLock.Core.Services;

public sealed class ConfigService
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    // Local loads keep legacy defaults. An imported replacement must contain every saved setting.
    private static readonly JsonSerializerOptions ImportOptions = new(Options)
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                type =>
                {
                    foreach (var property in type.Properties)
                        if (property.Set != null && !property.IsExtensionData) property.IsRequired = true;
                }
            }
        }
    };

    public bool Portable { get; }
    public string DirectoryPath { get; }

    public ConfigService(string baseDirectory)
    {
        Portable = File.Exists(Path.Combine(baseDirectory, "portable.flag"));
        DirectoryPath = Portable ? baseDirectory :
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SmartScreenLock");
    }

    private string FilePath => Path.Combine(DirectoryPath, "config.json");

    public AppConfig Load()
    {
        if (!File.Exists(FilePath))
        {
            var defaults = new AppConfig();
            Save(defaults);
            return defaults;
        }
        var config = JsonSerializer.Deserialize<AppConfig>(File.ReadAllBytes(FilePath), Options)
            ?? throw new InvalidDataException("配置文件内容为空");
        Validate(config);
        return config;
    }

    public static AppConfig ReadImport(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("schemaVersion", out _))
            throw new InvalidDataException("文件缺少必要配置，请选择由智能息屏导出的 JSON");
        CheckUniqueKeys(root);
        var config = root.Deserialize<AppConfig>(ImportOptions) ?? throw new InvalidDataException("配置文件为空");
        Validate(config);
        if (config.BluetoothLock.WatchedDevices.Any(d => d.MacAddress.Length > 0 &&
            !System.Text.RegularExpressions.Regex.IsMatch(d.MacAddress, @"\A([0-9a-fA-F]{2}:){5}[0-9a-fA-F]{2}\z")))
            throw new InvalidDataException("蓝牙设备地址格式无效");
        return config;
    }

    private static void CheckUniqueKeys(JsonElement node)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            foreach (var child in node.EnumerateArray()) CheckUniqueKeys(child);
        }
        if (node.ValueKind != JsonValueKind.Object) return;
        var keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var property in node.EnumerateObject())
        {
            if (!keys.Add(property.Name)) throw new InvalidDataException("配置字段重复 · " + property.Name);
            CheckUniqueKeys(property.Value);
        }
    }

    private static void Validate(AppConfig config)
    {
        if (config.SchemaVersion != 1 || config.BluetoothLock == null || config.General is not { LogRetentionDays: > 0 } ||
            config.Profiles is null || config.Profiles.Count(p => p?.Id == config.ActiveProfileId) != 1 ||
            config.Hotkeys is not { QuickScreenOff: not null, WakeKey: not null, SecondaryMonitorToggle: not null })
            throw new InvalidDataException("配置版本、情景或快捷键无效");
        if (config.MultiMonitor?.SecondaryMonitorDeviceNames is not { } monitors ||
            monitors.Any(string.IsNullOrWhiteSpace) || monitors.Distinct(StringComparer.OrdinalIgnoreCase).Count() != monitors.Length)
            throw new InvalidDataException("缺少副屏设备列表");
        if (!Enum.IsDefined(config.General.Theme) || config.General.RunAsAdmin && !config.General.AutoStartOnBoot)
            throw new InvalidDataException("主题或自启模式无效");
        foreach (var key in new[] { config.Hotkeys.QuickScreenOff, config.Hotkeys.WakeKey, config.Hotkeys.SecondaryMonitorToggle })
            if (string.IsNullOrWhiteSpace(key.Key) || key.Modifiers == null || !Enum.IsDefined(key.TriggerType)
                || key.Modifiers.Any(m => !Enum.IsDefined(m)) || key.Modifiers.Distinct().Count() != key.Modifiers.Length
                || (key.TriggerType == TriggerType.Combination) != (key.Modifiers.Length > 0))
                throw new InvalidDataException("快捷键格式无效");
        config.BluetoothLock.Validate();
        if (!Enum.IsDefined(config.BluetoothLock.MultiDevicePolicy) || config.BluetoothLock.WatchedDevices.Any(d =>
            !Enum.IsDefined(d.DetectionMode) || d.MacAddress == null || d.Name == null))
            throw new InvalidDataException("蓝牙设备信息或连接方式无效");
        var ids = new HashSet<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var profile in config.Profiles)
        {
            if (profile?.AcPolicy is null || profile.DcPolicy is null) throw new InvalidDataException("缺少电源策略");
            if (string.IsNullOrWhiteSpace(profile.Id) || !ids.Add(profile.Id) ||
                string.IsNullOrWhiteSpace(profile.Name) || !names.Add(profile.Name.Trim()))
                throw new InvalidDataException("情景名称和标识不能为空或重复");
            if (profile.PrivacyActions == null) throw new InvalidDataException("缺少隐私联动设置");
            if (profile.Exemptions == null) throw new InvalidDataException("缺少豁免设置");
            profile.Exemptions.Validate();
            if (!Enum.IsDefined(profile.ScreenOffMode) || !Enum.IsDefined(profile.AcPolicy.PowerActionType)
                || !Enum.IsDefined(profile.DcPolicy.PowerActionType) ||
                profile.Exemptions.ProcessWhitelist.Any(r => !Enum.IsDefined(r.Level)))
                throw new InvalidDataException("电源策略或白名单级别无效");
            if ((profile.AcPolicy.Validate() ?? profile.DcPolicy.Validate()) is string error)
                throw new InvalidDataException(error);
        }
        if (config.ProfileTriggers == null) throw new InvalidDataException("缺少情景触发设置");
        config.ProfileTriggers.Validate(ids);
    }

    public void Save(AppConfig config)
    {
        Directory.CreateDirectory(DirectoryPath);
        Export(FilePath, config);
    }

    public static void Export(string path, AppConfig config)
    {
        Validate(config);
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = File.Create(temp))
            {
                JsonSerializer.Serialize(file, config, Options);
                file.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
