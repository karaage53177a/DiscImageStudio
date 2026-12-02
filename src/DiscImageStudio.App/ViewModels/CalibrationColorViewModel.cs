using System.IO;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;
using DiscImageStudio.Localization;
using DiscImageStudio.Services;

namespace DiscImageStudio.ViewModels;

public partial class CalibrationViewModel
{
    private DvdColorCalibration? _colorTarget;
    [ObservableProperty] private bool _useMeasuredColorCalibration;
    public bool UseAssignedColorCalibration => !UseMeasuredColorCalibration;
    public bool ColorGeometryMismatch => _colorTarget is not null && !MatchesColorSetup(_colorTarget);
    public RelayCommand SelectMeasuredColorCommand => new(() => UseMeasuredColorCalibration = true);
    public RelayCommand SelectAssignedColorCommand => new(() => UseMeasuredColorCalibration = false);
    public RelayCommand RestoreColorGeometryCommand { get; private set; } = null!;
    partial void OnUseMeasuredColorCalibrationChanged(bool value)
    {
        ColorConfirmed = false;
        OnPropertyChanged(nameof(UseAssignedColorCalibration));
        RefreshColorCommands();
    }
    private void RestoreColorGeometry()
    {
        if (IsBusy || _colorTarget is not { } p) return;
        static string Number(double v) => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        SelectedDiscType = "DVD";
        _state.DvdTotalSectors = p.Sectors.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _state.DvdUsableSectors = p.UsableSectors.ToString(System.Globalization.CultureInfo.InvariantCulture);
        _state.DvdInnerRadius = Number(p.InnerRadiusMm);
        _state.DvdOuterRadius = Number(p.OuterRadiusMm);
        _state.DvdPitchLinear = Number(p.PitchLinear);
        _state.DvdPitchQuadratic = Number(p.PitchQuadratic);
        _state.DvdPitchCubic = Number(p.PitchCubic);
        ColorConfirmed = false;
        RefreshColorCommands();
    }
    private static readonly JsonSerializerOptions ColorJson = new() { WriteIndented = true };
    [ObservableProperty] private int _colorRed = 1;
    [ObservableProperty] private int _colorGreen = 2;
    [ObservableProperty] private int _colorBlue = 3;
    [ObservableProperty] private int _colorBlack = 4;
    [ObservableProperty] private bool _colorConfirmed;
    public IReadOnlyList<int> ColorRingChoices { get; } = [1, 2, 3, 4];
    public RelayCommand SelectColorModeCommand { get; private set; } = null!;
    public AsyncRelayCommand GenerateColorTargetCommand { get; private set; } = null!;
    public RelayCommand OpenColorTargetCommand { get; private set; } = null!;
    public RelayCommand ApplyColorCalibrationCommand { get; private set; } = null!;
    public string ColorCalibrationStatus => UseMeasuredColorCalibration && ParseRingColors() is null
        ? "リング1〜4の実測色を #RRGGBB 形式で4個入力してください。"
        : _shell.CurrentProject?.IsDvd == true && _shell.State.DvdUseRgbk
            && _shell.State.DvdColorCalibration is { } active && MatchesColorSetup(active)
            ? "DVDプロジェクトにカラー校正を適用済みです。デザイン投影でカラー表示されます。プロジェクトを保存してください。"
        : L.T(_state.DvdColorCalibration is { } saved && MatchesColorSetup(saved)
        ? "DvdColor.Applied" : _colorTarget is null ? "DvdColor.NoTarget"
        : !MatchesColorSetup(_colorTarget) ? "DvdColor.GeometryChanged" : "DvdColor.Measure");

    private void InitializeColorCommands()
    {
        RestoreColorGeometryCommand = new RelayCommand(RestoreColorGeometry, () => !IsBusy && ColorGeometryMismatch);
        SelectColorModeCommand = new RelayCommand(() => { SelectedDiscType = "DVD"; SelectStage(CalibrationStage.Color); }, () => !IsBusy);
        GenerateColorTargetCommand = new AsyncRelayCommand(GenerateColorTargetAsync, () => !IsBusy);
        OpenColorTargetCommand = new RelayCommand(OpenColorTarget, () => !IsBusy);
        ApplyColorCalibrationCommand = new RelayCommand(ApplyColorCalibration, CanApplyColorCalibration);
    }

    private DvdColorCalibration ReadColorSetup()
    {
        // Uses the same parameters as all three geometry calibration stages; no bleed or files.
        var p = ReadSetup();
        if (p.Kind != Core.Calibration.CalibrationDiscKind.Dvd)
            throw new ArgumentException(L.T("DvdColor.DvdOnly"));
        var result = new DvdColorCalibration(p.Sectors, p.OutputSectors, p.InnerRadiusMm, p.OuterRadiusMm,
            p.PitchLinear, p.PitchQuadratic, p.PitchCubic);
        if (!result.IsValid) throw new ArgumentException(L.T("DvdColor.DvdOnly"));
        return result;
    }

    private bool MatchesColorSetup(DvdColorCalibration profile)
    {
        try
        {
            var p = ReadColorSetup();
            return profile.Matches(p.Sectors, p.UsableSectors, p.InnerRadiusMm, p.OuterRadiusMm,
                p.PitchLinear, p.PitchQuadratic, p.PitchCubic);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException) { return false; }
    }

    private DvdColorCalibration? ColorResult => _colorTarget is { } target
        ? UseMeasuredColorCalibration && ParseRingColors() is { } measured
            ? target with { Red = 1, Green = 2, Blue = 3, Black = 4, MeasuredColors = measured }
            : target with { Red = ColorRed, Green = ColorGreen, Blue = ColorBlue, Black = ColorBlack, MeasuredColors = null }
        : null;
    private bool CanApplyColorCalibration() => !IsBusy && ColorConfirmed
        && (!UseMeasuredColorCalibration || ParseRingColors() is not null)
        && ColorResult is { IsValid: true } result && MatchesColorSetup(result);

    private void RefreshColorCommands()
    {
        OnPropertyChanged(nameof(ColorCalibrationStatus));
        OnPropertyChanged(nameof(ColorGeometryMismatch));
        RestoreColorGeometryCommand?.NotifyCanExecuteChanged();
        SelectColorModeCommand?.NotifyCanExecuteChanged();
        GenerateColorTargetCommand?.NotifyCanExecuteChanged();
        OpenColorTargetCommand?.NotifyCanExecuteChanged();
        ApplyColorCalibrationCommand?.NotifyCanExecuteChanged();
    }

    partial void OnColorConfirmedChanged(bool value) => RefreshColorCommands();
    partial void OnColorRedChanged(int value) { ColorConfirmed = false; RefreshColorCommands(); }
    partial void OnColorGreenChanged(int value) { ColorConfirmed = false; RefreshColorCommands(); }
    partial void OnColorBlueChanged(int value) { ColorConfirmed = false; RefreshColorCommands(); }
    partial void OnColorBlackChanged(int value) { ColorConfirmed = false; RefreshColorCommands(); }

    internal void InstallColorTarget(DvdColorCalibration target)
    {
        if (!target.IsValid) throw new InvalidDataException(L.T("DvdColor.Invalid"));
        _colorTarget = target;
        UseMeasuredColorCalibration = target.MeasuredColors is not null;
        MeasuredRingColors = target.MeasuredColors is { } colors ? string.Join(" ", colors.Select(c => $"#{c:X6}")) : string.Empty;
        ColorRed = target.Red; ColorGreen = target.Green; ColorBlue = target.Blue; ColorBlack = target.Black;
        ColorConfirmed = false;
        RefreshColorCommands();
    }

    private async Task GenerateColorTargetAsync()
    {
        if (IsBusy) return;
        DvdColorCalibration target;
        try { target = ReadColorSetup(); }
        catch (Exception ex) { Report(ex); return; }
        string? path = _shell.Dialogs?.PickSave(L.T("DvdRgbk.RawFilter"), ".iso", "dvd-r-color-calibration.iso");
        if (path is null) return;
        await RunAsync(L.T("DvdColor.Generating"), async token =>
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            string staging = Path.Combine(directory, $".dvd-color-{Guid.NewGuid():N}");
            Directory.CreateDirectory(staging);
            try
            {
                string stagedPath = Path.Combine(staging, Path.GetFileName(path));
                await Task.Run(() =>
                {
                    var options = new DvdStreamingOptions(checked((uint)target.Sectors), target.InnerRadiusMm,
                        target.OuterRadiusMm, PitchLinear: target.PitchLinear, PitchQuadratic: target.PitchQuadratic,
                        PitchCubic: target.PitchCubic, UsableSectors: checked((uint)target.UsableSectors));
                    using (var output = new FileStream(stagedPath, FileMode.CreateNew, FileAccess.Write))
                        DvdRgbkStreamingGenerator.GenerateColorCalibration(output, options, cancellationToken: token);
                    File.WriteAllText(Path.ChangeExtension(stagedPath, ".dvd-color.json"), JsonSerializer.Serialize(target, ColorJson));
                    // Replay uses the same raw DVD-R recording contract as ordinary RGBK artwork.
                    File.WriteAllText(stagedPath + ".json", JsonSerializer.Serialize(new
                    {
                        format = DvdImageMetadata.RgbkPayloadFormat, replayMedia = "dvd-r",
                        totalSectors = options.TotalSectors, sectorBytes = 2048,
                        imageMapping = new { options.TotalSectors, options.InnerRadiusMm, options.OuterRadiusMm,
                            options.ChannelBitLengthNm, options.PitchLinear, options.PitchQuadratic, options.PitchCubic,
                            usableSectors = options.OutputSectors },
                    }));
                }, token);
                token.ThrowIfCancellationRequested();
                CalibrationOutputPublisher.Publish(staging, directory);
                InstallColorTarget(target);
                _statusMessage = L.T("DvdColor.Generated");
            }
            finally { JobDiagnostics.TryCleanup(() => Directory.Delete(staging, true), _shell.AppendLog, staging); }
        });
    }

    private void OpenColorTarget()
    {
        string? path = _shell.Dialogs?.PickOpen(title: L.T("DvdColor.Open"), filter: "DVD color calibration|*.dvd-color.json");
        if (path is null) return;
        try
        {
            var target = JsonSerializer.Deserialize<DvdColorCalibration>(File.ReadAllText(path), ColorJson);
            if (target is not { IsValid: true }) throw new InvalidDataException(L.T("DvdColor.Invalid"));
            InstallColorTarget(target);
        }
        catch (Exception ex) { Report(ex); }
    }

    private void ApplyColorCalibration()
    {
        if (!CanApplyColorCalibration()) return;
        _state.DvdColorCalibration = ColorResult;
        if (_shell.CurrentProject?.IsDvd == true && ColorResult is { } result)
        {
            // Calibration has an independent parameter store. Applying a color result in
            // a DVD project must carry its geometry and palette into the drawing pipeline.
            var projectState = _shell.State;
            static string Number(double value) => value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            projectState.DvdTotalSectors = result.Sectors.ToString(System.Globalization.CultureInfo.InvariantCulture);
            projectState.DvdUsableSectors = result.UsableSectors.ToString(System.Globalization.CultureInfo.InvariantCulture);
            projectState.DvdInnerRadius = Number(result.InnerRadiusMm);
            projectState.DvdOuterRadius = Number(result.OuterRadiusMm);
            projectState.DvdPitchLinear = Number(result.PitchLinear);
            projectState.DvdPitchQuadratic = Number(result.PitchQuadratic);
            projectState.DvdPitchCubic = Number(result.PitchCubic);
            projectState.DvdColorCalibration = result;
            projectState.SynchronizePreviewGeometry(OpticalDiscFamily.Dvd);
            projectState.DvdUseRgbk = true;
            _statusMessage = "DVDプロジェクトに校正値を適用し、カラー描画を有効にしました。プロジェクトを保存してください。";
        }
        else _statusMessage = L.T("DvdColor.Applied");
        _shell.AppendLog(_statusMessage + Environment.NewLine);
        RefreshColorCommands();
    }
}
