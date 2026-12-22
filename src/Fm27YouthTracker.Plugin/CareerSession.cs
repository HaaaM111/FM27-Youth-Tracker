using Fm27YouthTracker.Core;

namespace Fm27YouthTracker.Plugin;

internal sealed record CareerLocation(string OutputDir, string DevelopmentProfile, string Label, string? Id);

/// <summary>Resolves a career only after the game world has settled.</summary>
internal sealed class CareerSession
{
    private readonly string _root;
    private readonly bool _automatic;
    private readonly string _manualProfile;
    private readonly string _legacyProfile;
    private readonly WorldVisibilityGate _gate = new();
    private CareerCatalog? _catalog;
    private string? _id;
    private string? _file;
    private string? _pendingFile;
    private bool _pending;
    private bool _sawInactive;
    private double _pendingAt;
    private DateOnly? _lastObserved;
    private bool _importAttempted;

    public CareerLocation? Location { get; private set; }
    public bool Ready { get; private set; }
    public string? Error { get; private set; }
    public int Generation { get; private set; }

    public CareerSession(string root, bool automatic, string manualProfile, string legacyProfile)
    {
        _root = root;
        _automatic = automatic;
        _manualProfile = manualProfile.Trim();
        _legacyProfile = legacyProfile.Trim();
        if (!automatic) return;
        try { _catalog = new CareerCatalog(root); }
        catch (Exception ex)
        {
            Error = "档案索引读取失败，请查看 plugin.log";
            PluginLog.Error("档案索引读取失败", ex);
        }
    }

    public void QueueLoad(string? file)
    {
        if (!_automatic) return;
        _pending = true;
        _pendingFile = file;
        _sawInactive = !GameWorldState.IsActive();
        _pendingAt = UnityEngine.Time.realtimeSinceStartup;
        Ready = false;
        _gate.Update(false, false, 0);
    }

    public void QueueNew() => QueueLoad(null);

    public void Saved(string? file)
    {
        if (!_automatic || !Ready || _id is null || string.IsNullOrWhiteSpace(file) || _catalog is null) return;
        try
        {
            _catalog.BindFile(_id, file);
            _file = file;
            if (Location is { } location)
                Location = location with { Label = "自动档案 " + _id };
            PluginLog.Info($"存档文件已关联本地档案 {_id}");
        }
        catch (Exception ex) { PluginLog.Error("关联存档档案失败", ex); }
    }

    public void Update(bool active, bool atMenu, DateOnly? date, double now)
    {
        if (atMenu)
        {
            Ready = false;
            Location = null;
            _id = _file = null;
            _lastObserved = null;
            if (_pending) _sawInactive = true;
            _gate.Update(false, false, now);
            return;
        }
        if (!active || date is null)
        {
            Ready = false;
            if (_pending) _sawInactive = true;
            _gate.Update(false, false, now);
            return;
        }
        if (_pending && !_sawInactive)
        {
            // The transition may have completed between polls. Do not attach an uncertain world to a known file.
            if (now - _pendingAt < 5) return;
            _pendingFile = null;
            _sawInactive = true;
            _gate.Update(false, false, now);
            return;
        }
        if (!_gate.Update(true, true, now)) return;

        try
        {
            if (_automatic)
            {
                if (_catalog is null)
                {
                    if (_pending || _id is null || (_lastObserved is { } previous && date.Value < previous))
                        ActivateTemporary();
                    _pending = false;
                    _pendingFile = null;
                    _lastObserved = date;
                    Ready = true;
                    return;
                }
                if (_pending || _id is null)
                {
                    _file = _pending ? _pendingFile : null;
                    _id = string.IsNullOrWhiteSpace(_file) ? _catalog.NewCareer(date.Value) :
                        _catalog.OpenFile(_file, date.Value);
                    Activate(_catalog.DirectoryFor(_id), "default",
                        (_file is null ? "临时档案 " : "自动档案 ") + _id, _id);
                }
                else if (_lastObserved is { } last && date.Value < last)
                {
                    _id = _catalog.Fork(_id, date.Value);
                    _file = null;
                    Activate(_catalog.DirectoryFor(_id), "default", "分支档案 " + _id, _id);
                }
                _catalog.Observe(_id!, date.Value);
                if (!_importAttempted && _legacyProfile.Length > 0)
                {
                    _importAttempted = true;
                    try
                    {
                        _catalog.ImportLegacy(_id!, _legacyProfile, date.Value);
                        PluginLog.Info($"旧档案 {_legacyProfile} 已导入 {_id}");
                    }
                    catch (Exception ex) { PluginLog.Error("旧档案导入失败", ex); }
                }
            }
            else if (Location is null)
            {
                var root = _root;
                var profile = _manualProfile;
                // A full automatic career ID can also be selected manually.
                if (profile.Length == 32 && profile.All(Uri.IsHexDigit))
                {
                    var careerDir = Path.Combine(_root, "careers", profile.ToLowerInvariant());
                    if (Directory.Exists(careerDir)) { root = careerDir; profile = "default"; }
                }
                Activate(root, profile, "手动档案 " + _manualProfile, null);
            }
            _pending = false;
            _pendingFile = null;
            _lastObserved = date;
            Error = null;
            Ready = true;
        }
        catch (Exception ex)
        {
            Error = "档案切换失败，请查看 plugin.log";
            PluginLog.Error("档案切换失败", ex);
            if (_automatic)
            {
                _catalog = null;
                ActivateTemporary();
                _pending = false;
                _pendingFile = null;
                _lastObserved = date;
                Ready = true;
            }
            else Ready = false;
        }
    }

    private void ActivateTemporary()
    {
        _id = Guid.NewGuid().ToString("N");
        _file = null;
        Activate(Path.Combine(_root, "careers", _id), "default", "临时档案 " + _id, _id);
    }

    private void Activate(string root, string profile, string label, string? id)
    {
        Location = new CareerLocation(root, profile, label, id);
        Generation++;
        PluginLog.Info($"当前{label}");
    }
}
