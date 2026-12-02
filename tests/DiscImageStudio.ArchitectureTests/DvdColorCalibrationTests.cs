using System.IO;
using System.Windows.Threading;
using DiscImageStudio.Core;
using DiscImageStudio.Dvd;
using DiscImageStudio.ImageIO;
using DiscImageStudio.Services;
using DiscImageStudio.ViewModels;

internal static class DvdColorCalibrationTests
{
    internal static void Run()
    {
        var directory = Directory.CreateTempSubdirectory("dvd-color-");
        try
        {
            CheckEngine(directory.FullName);
            CheckMeasurements();
            WpfTestHost.Run(() => CheckWorkflow(directory.FullName));
        }
        finally { directory.Delete(true); }
        Console.WriteLine("dvd-color-calibration: engine, validation, workflow, presets and project roundtrip passed");
    }

    private static DvdColorCalibration Profile => new(1600, 64, 24.1, 24.2, 0, 0, 0);
    private static void CheckMeasurements()
    {
        var rectangular = new BgraRaster(9, 5, Enumerable.Range(0,45).SelectMany(_ => new byte[] { 30, 20, 10, 255 }).ToArray());
        Require(DiscImageStudio.ColorSampleWindow.Sample(rectangular, 0, 0) == 0x0A141E, "rectangular image corner sampling");
        Require(DiscImageStudio.ColorSampleWindow.Sample(rectangular, 8, 4) == 0x0A141E, "sampling clips at image edges");
        Require(DiscImageStudio.ColorSampleWindow.Sample(rectangular, 9, 4) is null, "outside image rejected");
        Require(DiscImageStudio.ColorSampleWindow.Sample(new BgraRaster(3, 2, new byte[24]), 1, 1) is null, "transparent samples rejected");
        uint[] colors = [0xFF0000, 0xFFFF00, 0x00FF00, 0x0000FF];
        var mixer = new MeasuredColorMixer(colors);
        Require(mixer.Mix(255,255,0) == 0x0000FF00, "yellow uses the measured yellow texture");
        uint mix = mixer.Mix(120,80,60);
        Require(Enumerable.Range(0,4).Sum(i => (int)((mix >> (8*i)) & 255)) == 255, "mixture conserves area");
        var degenerate = new MeasuredColorMixer([0x808080,0x808080,0x808080,0x808080]);
        Require(degenerate.Mix(0,0,0) != 0, "degenerate palette has a finite solution");
        byte[] pixels = new byte[600*600*4];
        for (int y = 0; y < 600; y++)
        for (int x = 0; x < 600; x++)
        {
            double radius = Math.Sqrt(Math.Pow(x-299.5,2)+Math.Pow(y-299.5,2))/5;
            int ring = Math.Clamp((int)((radius-24)/8),0,3);
            uint color = colors[ring]; int index = (y*600+x)*4;
            pixels[index] = (byte)color; pixels[index+1] = (byte)(color>>8); pixels[index+2] = (byte)(color>>16); pixels[index+3] = 255;
        }
        Require(CalibrationViewModel.ReadRingColors(new BgraRaster(600,600,pixels),24,56,270).SequenceEqual(colors), "scan sampling recovers four observed colors");
        var profile = Profile with { MeasuredColors = colors };
        var restored = System.Text.Json.JsonSerializer.Deserialize<DvdColorCalibration>(System.Text.Json.JsonSerializer.Serialize(profile));
        Require(restored!.MeasuredColors!.SequenceEqual(colors) && restored.IsValid, "measured palette roundtrip");
    }
    private static DvdStreamingOptions Options => new(1600, 24.1, 24.2, UsableSectors: 64);

    private static void CheckEngine(string directory)
    {
        Require(DvdRgbkProject.FitsCapacity(Options,1600,1600), "larger free capacity accepts calibrated output range");
        Require(DvdRgbkProject.FitsCapacity(Options,1600,64), "exact free capacity accepted");
        Require(!DvdRgbkProject.FitsCapacity(Options,1600,63), "insufficient free capacity rejected");
        Require(!DvdRgbkProject.FitsCapacity(Options,1700,1700), "different total geometry rejected");
        var reported = new DvdStreamingOptions(2297888,24.06,58.22,
            ColorCalibration: new DvdColorCalibration(2297888,2297888,24.06,58.22,0,0,0));
        Require(DvdRgbkProject.FitsCapacity(reported,2298496,2298496), "reported 608-sector difference accepts user-calibrated DVD-R");
        Require(DvdRgbkProject.RecordableCapacityForBurn(reported,2298496,2298496) == 2298496,
            "tray-lock check uses probed physical capacity");
        Require(reported.TotalSectors == 2297888 && reported.OutputSectors == 2297888,
            "accepting larger media does not rescale calibrated geometry or output");
        Require(!DvdRgbkProject.FitsCapacity(reported,2297872,2297872), "smaller medium rejected");
        Require(!DvdRgbkProject.FitsCapacity(reported,2298496,2297872), "insufficient writable range rejected");
        Require(!DvdRgbkStreamingGenerator.IsSupported(Options), "uncalibrated custom geometry stays unavailable");
        var options = Options with { ColorCalibration = Profile };
        Require(DvdRgbkStreamingGenerator.GetMediaKind(options) == DvdRgbkMediaKind.DvdR, "calibrated custom DVD-R is enabled");
        Require(!DvdRgbkStreamingGenerator.IsSupported(options with { OuterRadiusMm = 24.21 }), "geometry edits invalidate calibration");
        Require(!DvdRgbkStreamingGenerator.IsSupported(options with { UsableSectors = 48 }), "capacity edits invalidate calibration");
        Require(!DvdRgbkStreamingGenerator.IsSupported(options with { ReadCompatibility = true }), "read compatibility remains excluded");
        Require(!DvdRgbkStreamingGenerator.IsSupported(options with { ColorCalibration = Profile with { Red = 2 } }), "duplicate assignments rejected");
        Require(!(Profile with { Sectors = 4_000_000 }).IsValid, "dual-layer calibration rejected");
        Require(!(Profile with { OuterRadiusMm = double.NaN }).IsValid, "non-finite geometry rejected");
        using var target = new MemoryStream();
        var summary = DvdRgbkStreamingGenerator.GenerateColorCalibration(target, Options);
        Require(target.Length == 64 * 2048 && summary.BytesWritten == target.Length, "color target covers exact writable capacity");
        using var cancelled = new MemoryStream();
        try
        {
            DvdRgbkStreamingGenerator.GenerateColorCalibration(cancelled, Options, cancellationToken: new CancellationToken(true));
            throw new InvalidOperationException("Cancellation was ignored");
        }
        catch (OperationCanceledException) { Require(cancelled.Length == 0, "cancel before any output"); }

        string image = Path.Combine(directory, "red.png");
        byte[] rgba = new byte[32 * 32 * 4];
        for (int i = 0; i < rgba.Length; i += 4) { rgba[i] = 255; rgba[i + 3] = 255; }
        RasterCodec.SavePng(image, 32, 32, rgba, grayscale: false);
        using var red = new MemoryStream();
        using var green = new MemoryStream();
        DvdRgbkStreamingGenerator.Generate(image, red, options);
        DvdRgbkStreamingGenerator.Generate(image, green, options with { ColorCalibration = Profile with { Red = 2, Green = 1 } });
        Require(red.Length == target.Length && !red.ToArray().SequenceEqual(green.ToArray()), "measured assignments change encoded textures");

        foreach (var preset in DiscPresetJsonStore.LoadBuiltIn().DvdPresets.Where(p => p.Id is
            DvdRgbkStreamingGenerator.PresetId or "verbatim-dvd-r-azo-43533" or "verbatim-dvd-r-azo-43523" or "ritek-dvd-r-e-series"))
            Require(DvdRgbkStreamingGenerator.IsSupported(new DvdStreamingOptions(preset.TotalSectors,
                preset.InnerRadiusMm, preset.OuterRadiusMm, PitchLinear: preset.PitchLinear,
                PitchQuadratic: preset.PitchQuadratic, PitchCubic: preset.PitchCubic, UsableSectors: preset.UsableSectors)),
                "legacy measured presets stay supported");
    }

    private static void CheckWorkflow(string directory)
    {
        var shell = new ShellViewModel(Dispatcher.CurrentDispatcher);
        var state = new DiscParametersState(Path.Combine(directory, "presets.json"));
        state.LoadPresets();
        state.DvdTotalSectors = "1600"; state.DvdUsableSectors = "64";
        state.DvdInnerRadius = "24.1"; state.DvdOuterRadius = "24.2";
        state.DvdPitchLinear = state.DvdPitchQuadratic = state.DvdPitchCubic = "0";
        var model = new CalibrationViewModel(shell, state);
        try
        {
            model.SelectColorModeCommand.Execute(null);
            Require(model.IsColorMode && model.IsDvdSetup, "fourth stage selects DVD");
            model.ColorConfirmed = true;
            Require(!model.ApplyColorCalibrationCommand.CanExecute(null), "a confirmation without target cannot enable color");
            model.InstallColorTarget(Profile);
            Require(!model.ColorConfirmed, "opening target requires inspection again");
            model.ColorRed = 2; model.ColorGreen = 1; model.ColorConfirmed = true;
            Require(model.ApplyColorCalibrationCommand.CanExecute(null), "valid measured permutation can apply");
            model.ApplyColorCalibrationCommand.Execute(null);
            var measured = Profile with { Red = 2, Green = 1 };
            Require(state.DvdColorCalibration == measured, "applied measured result stored");
            state.DvdOuterRadius = "24.21";
            Require(!model.ApplyColorCalibrationCommand.CanExecute(null), "changed setup cannot reuse target");
            model.UseMeasuredColorCalibration = true;
            model.MeasuredRingColors = "#8E385B #84684D #3C6965 #0A2F4C";
            Require(model.RestoreColorGeometryCommand.CanExecute(null), "mismatch offers geometry recovery");
            model.RestoreColorGeometryCommand.Execute(null);
            Require(!model.ColorGeometryMismatch && !model.ColorConfirmed && model.MeasuredRingColors.Contains("#8E385B"), "recovery preserves colors and requires confirmation");
            model.ColorConfirmed = true;
            Require(model.ApplyColorCalibrationCommand.CanExecute(null), "measured colors can apply after geometry recovery");
            model.MeasuredRingColors = "bad";
            model.ColorConfirmed = true;
            Require(!model.ApplyColorCalibrationCommand.CanExecute(null), "measured mode does not fall back to assignments");
            model.UseMeasuredColorCalibration = false;
            model.ColorConfirmed = true;
            Require(model.ApplyColorCalibrationCommand.CanExecute(null), "assigned mode ignores hidden measured input");
            state.DvdOuterRadius = "24.2";
            model.ColorBlack = 2; model.ColorConfirmed = true;
            Require(!model.ApplyColorCalibrationCommand.CanExecute(null), "duplicate ring rejected in UI");
            model.ShowPresetSaveDialog = () => new("Calibrated custom DVD-R");
            model.SaveAsPresetCommand.Execute(null);
            var reloaded = new DiscParametersState(Path.Combine(directory, "presets.json"));
            reloaded.LoadPresets();
            var preset = reloaded.DvdPresets.Single(p => p.DisplayName == "Calibrated custom DVD-R");
            Require(preset.DvdColorCalibration == measured, "preset roundtrip preserves measured permutation");
            var dialog = new ProjectDialogViewModel(reloaded,
                new ProjectDialogRequest(false, OpticalDiscFamily.Dvd, preset.Id),
                new RecentTemplateStore(Path.Combine(directory, "recent.json")), directory)
                { Name = "Color test", SaveDirectory = directory };
            dialog.ConfirmCommand.Execute(null);
            Require(dialog.Result?.DvdColorCalibration == measured, "new project dialog carries calibration");
            var now = DateTimeOffset.UtcNow;
            var project = new ProjectDocument(ProjectJsonStore.CurrentSchemaVersion, "Color test", ProjectDocument.DvdFamily,
                new ProjectGeometry(24.1, 24.2, 1600, UsableSectors: 64, DvdColorCalibration: measured), [],
                new ProjectOutputs(Path.Combine(directory, "image.iso"), false, "", "DISC_IMAGE", false, DvdUseRgbk: true),
                null, null, now, now);
            string path = Path.Combine(directory, "test.discproj");
            ProjectJsonStore.Save(path, project);
            var loaded = ProjectJsonStore.Load(path);
            var legacy = loaded with { Outputs = loaded.Outputs with { DvdUseRgbk = false, DvdColorModeExplicit = false } };
            ProjectSession.ApplyToState(legacy, reloaded);
            Require(reloaded.DvdUseRgbk, "legacy calibrated project restores color mode");
            var monochrome = legacy with { Outputs = legacy.Outputs with { DvdColorModeExplicit = true } };
            ProjectSession.ApplyToState(monochrome, reloaded);
            Require(!reloaded.DvdUseRgbk, "explicit monochrome selection survives reopen");
            Require(ProjectSession.CaptureOutputs(monochrome, reloaded).DvdColorModeExplicit,
                "saving records an explicit mode selection");
            ProjectSession.ApplyToState(loaded, reloaded);
            Require(ProjectSession.CaptureGeometry(loaded, reloaded) == project.Geometry, "project and state preserve calibration");
            Require(DvdRgbkProject.IsAvailable(loaded, reloaded) && DvdRgbkProject.ReadOptions(loaded, reloaded).ColorCalibration == measured,
                "export and burn receive saved calibration");
            reloaded.DvdPitchCubic = "0.001";
            Require(!DvdRgbkProject.IsAvailable(loaded, reloaded), "edited project is unavailable until recalibrated");
            typeof(ShellViewModel).GetProperty(nameof(ShellViewModel.CurrentProject))!.SetValue(shell, project);
            shell.IsProjectOpen = true;
            ProjectSession.ApplyToState(project, shell.State);
            shell.State.DvdUseRgbk = false;
            model.InstallColorTarget(Profile);
            model.UseMeasuredColorCalibration = true;
            model.MeasuredRingColors = "#8E385B #84684D #3C6965 #0A2F4C";
            model.ColorConfirmed = true;
            model.ApplyColorCalibrationCommand.Execute(null);
            shell.LivePreview.SelectedFamily = OpticalDiscFamily.Dvd;
            Require(shell.State.DvdUseRgbk && shell.LivePreview.IsDvdRgbkDesignPreview,
                "applying calibration enables color design preview in the open DVD project");
            Require(DvdRgbkProject.ReadOptions(project, shell.State).ColorCalibration?.MeasuredColors is { Length: 4 },
                "project export and preview receive measured colors");
        }
        finally { model.OnWindowClosed(); shell.Calibration.OnWindowClosed(); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException("DVD color calibration: " + message);
    }
}
