using System;
using System.Collections.Generic;
using ObsClipsCompanion;

static class Tests
{
    private static int _passed = 0;
    private static int _failed = 0;

    static int Main()
    {
        Run("PackMonitors: single monitor", TestPackSingleMonitor);
        Run("PackMonitors: two monitors vertically centered", TestPackTwoMonitorsCentered);
        Run("PackMonitors: three monitors exceeding 8192 uses 2 rows", TestPackThreeMonitorsTwoRows);
        Run("EstimateTypicalMbps: 30fps < 60fps, AV1 < HEVC < H.264, Light < Balanced < High", TestBitrateEstimates);
        Run("BuildMpvInputConf: exact F-key crop lines", TestBuildMpvInputConf);
        Run("BuildEncoderJson: H.264 gets B-frames even on Pascal (no HEVC B-frames)", TestH264BFramesOnPascal);
        Run("DetectGpu: returns valid vendor and codecs", TestDetectGpu);

        Console.WriteLine("\nResult: {0} passed, {1} failed", _passed, _failed);
        return _failed == 0 ? 0 : 1;
    }

    static void Run(string name, Action test)
    {
        try
        {
            test();
            _passed++;
            Console.WriteLine("PASS: " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("FAIL: " + name + " -> " + ex.Message);
        }
    }

    static void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    static void TestPackSingleMonitor()
    {
        var list = new List<MonitorInfo>
        {
            new MonitorInfo { DeviceName = "DISPLAY1", Width = 2560, Height = 1440 }
        };
        var canvas = HardwareDetector.PackMonitors(list, 8192);
        Assert(canvas.Width == 2560 && canvas.Height == 1440, "Expected 2560x1440, got " + canvas.Width + "x" + canvas.Height);
        Assert(!canvas.UsedTwoRows, "Single monitor should not use two rows");
        Assert(canvas.Items[0].X == 0 && canvas.Items[0].Y == 0, "Expected origin (0,0)");
    }

    static void TestPackTwoMonitorsCentered()
    {
        var list = new List<MonitorInfo>
        {
            new MonitorInfo { DeviceName = "DISPLAY2", Width = 3440, Height = 1440 },
            new MonitorInfo { DeviceName = "DISPLAY3", Width = 1440, Height = 2560 }
        };
        var canvas = HardwareDetector.PackMonitors(list, 8192);
        Assert(canvas.Width == 4880 && canvas.Height == 2560, "Expected 4880x2560");
        Assert(!canvas.UsedTwoRows, "Two monitors under 8192 should be side-by-side");
        Assert(canvas.Items[0].X == 0 && canvas.Items[0].Y == 560, "Expected Display2 centered at (0,560)");
        Assert(canvas.Items[1].X == 3440 && canvas.Items[1].Y == 0, "Expected Display3 at (3440,0)");
    }

    static void TestPackThreeMonitorsTwoRows()
    {
        var list = new List<MonitorInfo>
        {
            new MonitorInfo { DeviceName = "D1", Width = 3840, Height = 2160 },
            new MonitorInfo { DeviceName = "D2", Width = 3440, Height = 1440 },
            new MonitorInfo { DeviceName = "D3", Width = 1440, Height = 2560 }
        };
        var canvas = HardwareDetector.PackMonitors(list, 8192);
        Assert(canvas.UsedTwoRows, "8720px wide should trigger 2-row packing");
        Assert(canvas.Width <= 8192 && canvas.Height <= 8192, "Packed canvas must fit within 8192x8192");
        Assert(canvas.Width == 5280 && canvas.Height == 3600, "Expected 5280x3600, got " + canvas.Width + "x" + canvas.Height);
    }

    static void TestBitrateEstimates()
    {
        double hevc60Bal = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 60, "Balanced", "obs_nvenc_hevc_tex");
        double hevc30Bal = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 30, "Balanced", "obs_nvenc_hevc_tex");
        double hevc60Light = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 60, "Light", "obs_nvenc_hevc_tex");
        double hevc60High = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 60, "High", "obs_nvenc_hevc_tex");
        double av1 = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 60, "Balanced", "obs_nvenc_av1_tex");
        double h264 = ObsConfigWriter.EstimateTypicalMbps(4880, 2560, 60, "Balanced", "obs_nvenc_h264_tex");
        double max = ObsConfigWriter.EstimateMaxMbps(4880, 2560, 60, "Balanced", "obs_nvenc_hevc_tex");

        Assert(hevc30Bal < hevc60Bal, "30fps should be lower than 60fps");
        Assert(hevc60Light < hevc60Bal && hevc60Bal < hevc60High, "Light < Balanced < High");
        Assert(av1 < hevc60Bal && hevc60Bal < h264, "AV1 < HEVC < H.264");
        Assert(max > hevc60Bal, "Max must exceed typical");
    }

    static void TestBuildMpvInputConf()
    {
        var s = new CompanionSettings
        {
            CanvasWidth = 4880,
            CanvasHeight = 2560,
            CanvasMonitors = new List<CanvasMonitorLayout>
            {
                new CanvasMonitorLayout { Name = "Main", X = 0, Y = 560, Width = 3440, Height = 1440 },
                new CanvasMonitorLayout { Name = "Side", X = 3440, Y = 0, Width = 1440, Height = 2560 }
            }
        };
        string conf = PlayerHelper.BuildMpvInputConf(s);
        Assert(conf.Contains("F1 set video-crop 3440x1440+0+560"), "Missing F1 line");
        Assert(conf.Contains("F2 set video-crop 1440x2560+3440+0"), "Missing F2 line");
        Assert(conf.Contains("F3 set video-crop \"\""), "Missing F3 reset line");
    }

    static void TestH264BFramesOnPascal()
    {
        var pascal = new GpuInfo { Vendor = "NVIDIA", Generation = "Pascal (GTX 10)", SupportsHevcBFrames = false };
        string hevcJson = ObsConfigWriter.BuildEncoderJson("obs_nvenc_hevc_tex", "Balanced", pascal);
        string h264Json = ObsConfigWriter.BuildEncoderJson("obs_nvenc_h264_tex", "Balanced", pascal);

        Assert(hevcJson.Contains("\"bf\":0"), "Pascal HEVC should have bf:0, got: " + hevcJson);
        Assert(h264Json.Contains("\"bf\":2"), "Pascal H.264 should have bf:2, got: " + h264Json);
    }

    static void TestDetectGpu()
    {
        var gpu = HardwareDetector.DetectGpu();
        Assert(!string.IsNullOrEmpty(gpu.Name), "GPU name should not be empty");
        Assert(gpu.SupportedCodecs.Count > 0, "At least one codec must be offered");
    }
}
