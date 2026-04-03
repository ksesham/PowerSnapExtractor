// Copyright (c) Microsoft Corporation. All rights reserved.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using PowerSnapExtractor.Models;

// EMI channel name for system power
const string SysPowerChannel = "SYS";
const string QC_8380 = "QC_8380";

// Threshold for high frequency background work (in MHz)
const int HighFrequencyThreshold = 1800;

// Threshold: focus time < 10% → treat as background
const double focusThresholdPct = 10.0;

// Parse command-line args for optional time filter (hours)
int? filterHours = null;
for (int i = 0; i < args.Length; i++)
{
    if ((args[i] == "--hours" || args[i] == "-h") && i + 1 < args.Length &&
        int.TryParse(args[i + 1], out int hours))
    {
        filterHours = hours;
    }
}

// Step 1: Run powercfg /sleepstudy /json
Console.WriteLine("Running powercfg /sleepstudy /json...");
string sleepStudyJson = RunPowerCfgSleepStudy();

if (string.IsNullOrEmpty(sleepStudyJson))
{
    Console.Error.WriteLine("No sleep study data returned. Make sure to run as Administrator.");
    return 1;
}

Console.WriteLine("Sleep study data received. Extracting PowerSnapData...\n");

// Step 2: Parse and extract PowerSnapData entries
var options = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
using var doc = JsonDocument.Parse(sleepStudyJson);
var root = doc.RootElement;

var powerSnapDataList = new List<PowerSnapData>();

DateTime? cutoffTime = null;
if (filterHours.HasValue)
{
    cutoffTime = DateTime.UtcNow.AddHours(-filterHours.Value);
    Console.WriteLine($"Filtering events from the last {filterHours.Value} hour(s) (since {cutoffTime:yyyy-MM-dd HH:mm:ss} UTC)\n");
}

if (root.TryGetProperty("ScenarioInstances", out var scenarios) && scenarios.ValueKind == JsonValueKind.Array)
{
    foreach (var scenario in scenarios.EnumerateArray())
    {
        if (scenario.TryGetProperty("PowerSnapData", out var powerSnapData) && powerSnapData.ValueKind == JsonValueKind.Array)
        {
            foreach (var powerSnapEvent in powerSnapData.EnumerateArray())
            {
                var powerSnap = JsonSerializer.Deserialize<PowerSnapData>(
                    powerSnapEvent.GetRawText(), options);

                if (powerSnap?.Metadata?.StartTime != null &&
                    powerSnap.Metadata.IsDC == true &&
                    powerSnap.Metadata.SessionType == "Active" &&
                    DateTime.TryParse(powerSnap.Metadata.StartTime, null,
                        DateTimeStyles.RoundtripKind, out DateTime eventTime))
                {
                    if (eventTime.Kind == DateTimeKind.Local)
                        eventTime = eventTime.ToUniversalTime();

                    if (cutoffTime.HasValue && eventTime < cutoffTime.Value)
                        continue;

                    powerSnapDataList.Add(powerSnap);
                }
            }
        }
    }
}

if (powerSnapDataList.Count == 0)
{
    Console.WriteLine("No DC + ScreenOn PowerSnapData entries found within the specified time range.");
    return 0;
}

// Step 3: Aggregate
ProcessPowerSnapData(powerSnapDataList);
Console.WriteLine($"\nTotal PowerSnapData entries collected: {powerSnapDataList.Count}");
return 0;

// ─── Helper methods ───

static string RunPowerCfgSleepStudy()
{
    string outputFile = Path.Combine(Path.GetTempPath(), "sleepstudy-temp.json");

    try
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo
        {
            FileName = "powercfg",
            Arguments = $"/sleepstudy /json /output \"{outputFile}\"",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };

        process.Start();
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            string error = process.StandardError.ReadToEnd();
            throw new Exception($"powercfg failed with exit code {process.ExitCode}: {error}");
        }

        if (File.Exists(outputFile))
        {
            return File.ReadAllText(outputFile);
        }
        else
        {
            throw new Exception("Sleep study report was not generated. The command may have failed.");
        }
    }
    finally
    {
        if (File.Exists(outputFile))
        {
            try { File.Delete(outputFile); }
            catch { Console.Error.WriteLine($"Warning: Could not delete temp file: {outputFile}"); }
        }
    }
}

void ProcessPowerSnapData(List<PowerSnapData> powerSnapDataList)
{
    long totalPower = 0;
    ulong totalSocPower = 0;
    ulong totalDisplayPower = 0;
    ulong totalCpu = 0;
    ulong totalPackage = 0;
    ulong totalGpu = 0;
    ulong totalNpu = 0;
    ulong totalDuration = 0;

    var durationByPowerMode = new Dictionary<string, ulong>();
    var emiChannelPower = new Dictionary<string, ulong>();
    var appPowerAggregation = new Dictionary<string, ulong>();
    var appFocusTime = new Dictionary<string, ulong>();

    ulong bigTotalCycles = 0;
    ulong littleTotalCycles = 0;
    ulong bigBackgroundCycles = 0;
    ulong littleBackgroundCycles = 0;
    ulong bigHighFreqBackgroundCycles = 0;
    ulong littleHighFreqBackgroundCycles = 0;

    foreach (var data in powerSnapDataList)
    {
        ulong duration = data.Metadata?.Duration ?? 0;
        totalDuration += duration;

        totalPower += (data.Power?.Metadata?.TotalPower ?? 0) * (long)duration;
        totalCpu += (data.Power?.Metadata?.CpuPower ?? 0) * duration;
        totalPackage += (data.Power?.Metadata?.PackagePower ?? 0) * duration;
        totalGpu += (data.Power?.Metadata?.GpuPower ?? 0) * duration;
        totalNpu += (data.Power?.Metadata?.NpuPower ?? 0) * duration;

        // Power mode duration
        string? powerMode = data.Metadata?.PowerMode;
        if (powerMode != null)
        {
            if (!durationByPowerMode.TryAdd(powerMode, duration))
                durationByPowerMode[powerMode] += duration;
        }

        // Display power
        totalDisplayPower += (data.AppPower?.Metadata?.DisplayPowerSessionInMilliwatts ?? 0) * duration;

        // App power records
        foreach (var appRecord in data.AppPower?.AppPowerRecords ?? Enumerable.Empty<AppPowerRecord>())
        {
            if (string.IsNullOrEmpty(appRecord.AppName)) continue;
            ulong appPower = (appRecord.AppPower ?? 0) * duration;
            if (!appPowerAggregation.TryAdd(appRecord.AppName, appPower))
                appPowerAggregation[appRecord.AppName] += appPower;
        }

        // App focus time
        foreach (var appFocusRecord in data.AppPower?.AppFocusRecords ?? Enumerable.Empty<AppFocusRecord>())
        {
            if (string.IsNullOrEmpty(appFocusRecord.AppName)) continue;
            double focusPct = appFocusRecord.PercentOfFocusPower.GetValueOrDefault(0.0);
            ulong focusTime = (ulong)Math.Round((focusPct / 100.0) * duration);
            if (!appFocusTime.TryAdd(appFocusRecord.AppName, focusTime))
                appFocusTime[appFocusRecord.AppName] += focusTime;
        }

        // EMI channel data
        var emi = data.Power?.EmiChannelsPower;
        if (emi != null)
        {
            foreach (var channel in emi)
            {
                if (string.IsNullOrEmpty(channel.ChannelName)) continue;
                ulong channelPower = (channel.ChannelPowerInMilliwatts ?? 0) * duration;
                if (!emiChannelPower.TryAdd(channel.ChannelName, channelPower))
                    emiChannelPower[channel.ChannelName] += channelPower;
            }
        }

        // CPU power management metrics
        ulong eventBigTotalCycles = data.CpuPowerManagement?.Metadata?.BigTotalCycles ?? 0;
        ulong eventLittleTotalCycles = data.CpuPowerManagement?.Metadata?.LittleTotalCycles ?? 0;
        bigTotalCycles += eventBigTotalCycles;
        littleTotalCycles += eventLittleTotalCycles;

        var pStateData = data.CpuPowerManagement?.PState;
        if (pStateData != null)
        {
            int highFreqIdx = HighFrequencyThreshold / 100;
            int sumBigHigh = pStateData.BigHighQosHistogram?.Sum() ?? 0;
            int sumBigLow = pStateData.BigLowQosHistogram?.Sum() ?? 0;
            int sumLittleHigh = pStateData.LittleHighQosHistogram?.Sum() ?? 0;
            int sumLittleLow = pStateData.LittleLowQosHistogram?.Sum() ?? 0;

            ulong bigQosTotal = (ulong)(sumBigHigh + sumBigLow);
            if (bigQosTotal > 0)
            {
                bigBackgroundCycles += (eventBigTotalCycles * (ulong)sumBigLow) / bigQosTotal;
                int sumBigBgHighFreq = (pStateData.BigLowQosHistogram != null && pStateData.BigLowQosHistogram.Length > highFreqIdx)
                    ? pStateData.BigLowQosHistogram.Skip(highFreqIdx).Sum()
                    : 0;
                bigHighFreqBackgroundCycles += (eventBigTotalCycles * (ulong)sumBigBgHighFreq) / bigQosTotal;
            }

            ulong littleQosTotal = (ulong)(sumLittleHigh + sumLittleLow);
            if (littleQosTotal > 0)
            {
                littleBackgroundCycles += (eventLittleTotalCycles * (ulong)sumLittleLow) / littleQosTotal;
                int sumLittleBgHighFreq = (pStateData.LittleLowQosHistogram != null && pStateData.LittleLowQosHistogram.Length > highFreqIdx)
                    ? pStateData.LittleLowQosHistogram.Skip(highFreqIdx).Sum()
                    : 0;
                littleHighFreqBackgroundCycles += (eventLittleTotalCycles * (ulong)sumLittleBgHighFreq) / littleQosTotal;
            }
        }
    }

    // Calculate weighted averages
    totalPower /= (long)totalDuration;
    totalCpu /= totalDuration;
    totalPackage /= totalDuration;
    totalGpu /= totalDuration;
    totalNpu /= totalDuration;
    totalDisplayPower /= totalDuration;

    // EMI channel weighted averages + SoC power override
    if (emiChannelPower.Count > 0)
    {
        var averageEmiChannelPower = emiChannelPower
            .ToDictionary(c => c.Key, c => (double)c.Value / totalDuration);

        if (averageEmiChannelPower.TryGetValue(SysPowerChannel, out double sysAverageMw))
            totalPower = (long)sysAverageMw;

        ulong emiSocPower = CalculateSocPowerFromEmiChannels(QC_8380, averageEmiChannelPower);
        if (emiSocPower > 0)
            totalSocPower = emiSocPower;
    }

    // Top apps by power
    var topAppsByPower = appPowerAggregation
        .Select(app => new { AppName = app.Key, AveragePower = app.Value / totalDuration })
        .OrderByDescending(app => app.AveragePower)
        .Take(20)
        .ToList();

    // Top apps by focus time
    var topFocusApps = appFocusTime
        .Select(app => new
        {
            AppName = app.Key,
            FocusTimePercentage = Math.Round((double)app.Value / totalDuration * 100.0, 0)
        })
        .OrderByDescending(app => app.FocusTimePercentage)
        .Take(20)
        .ToList();

    // Background work metrics
    uint backgroundWorkPct = 0;
    uint highFreqBackgroundWorkPct = 0;

    ulong totalCyclesSum = bigTotalCycles + littleTotalCycles;
    ulong totalBgCycles = bigBackgroundCycles + littleBackgroundCycles;

    if (totalCyclesSum > 0)
        backgroundWorkPct = (uint)(totalBgCycles * 100 / totalCyclesSum);

    if (totalBgCycles > 0)
        highFreqBackgroundWorkPct = (uint)((bigHighFreqBackgroundCycles + littleHighFreqBackgroundCycles) * 100 / totalBgCycles);

    // Top background apps
    var focusPctByApp = topFocusApps.ToDictionary(x => x.AppName, x => x.FocusTimePercentage, StringComparer.Ordinal);
    var topFocusAppNames = new HashSet<string>(focusPctByApp.Keys, StringComparer.Ordinal);

    var topBackgroundAppsByPower = topAppsByPower
        .Select(app =>
        {
            focusPctByApp.TryGetValue(app.AppName, out var focusPct);
            bool isBackground = !topFocusAppNames.Contains(app.AppName) || (focusPct < focusThresholdPct);
            return new { app.AppName, app.AveragePower, FocusPct = focusPct, IsBackground = isBackground };
        })
        .Where(x => x.IsBackground)
        .OrderByDescending(x => x.AveragePower)
        .Take(10)
        .ToList();

    // Output
    Console.WriteLine("\n═════════════════════════════════════");
    Console.WriteLine("          AGGREGATED DATA\n");
    Console.WriteLine($"Total Power:              {totalPower} mW");
    Console.WriteLine($"SoC Power:                {totalSocPower} mW");
    Console.WriteLine($"Display Power:            {totalDisplayPower} mW");
    Console.WriteLine($"CPU Power:                {totalCpu} mW");
    Console.WriteLine($"Package Power:            {totalPackage} mW");
    Console.WriteLine($"GPU Power:                {totalGpu} mW");
    Console.WriteLine($"NPU Power:                {totalNpu} mW");
    Console.WriteLine($"BackgroundWorkPct:        {backgroundWorkPct}");
    Console.WriteLine($"HighFreqBackgroundWorkPct:{highFreqBackgroundWorkPct}");

    Console.WriteLine("\n%Duration by Power Mode:");
    foreach (var kvp in durationByPowerMode)
        Console.WriteLine($"  {kvp.Key}: {kvp.Value * 100 / totalDuration}%");

    Console.WriteLine("\nTop Power-Consuming Apps:");
    foreach (var app in topAppsByPower)
        Console.WriteLine($"  {app.AppName}: {app.AveragePower} mW");

    Console.WriteLine("\nTop Apps by Focus Time:");
    foreach (var app in topFocusApps)
        Console.WriteLine($"  {app.AppName}: {app.FocusTimePercentage}%");

    Console.WriteLine("\nTop Background Apps:");
    foreach (var app in topBackgroundAppsByPower)
        Console.WriteLine($"  {app.AppName}: {app.AveragePower} mW");

    Console.WriteLine("\n═════════════════════════════════════");
}

static ulong CalculateSocPowerFromEmiChannels(string socModel, Dictionary<string, double> emiChannelPower)
{
    ulong socPower = 0;

    if (string.IsNullOrEmpty(socModel) || emiChannelPower.Count == 0)
        return socPower;

    if (socModel == QC_8380)
    {
        if (emiChannelPower.TryGetValue("CPU_CLUSTER_0", out double cluster0Power))
            socPower += (ulong)cluster0Power;
        if (emiChannelPower.TryGetValue("CPU_CLUSTER_1", out double cluster1Power))
            socPower += (ulong)cluster1Power;
        if (emiChannelPower.TryGetValue("CPU_CLUSTER_2", out double cluster2Power))
            socPower += (ulong)cluster2Power;

        socPower *= 2;
    }

    return socPower;
}
