// Copyright (c) Microsoft Corporation. All rights reserved.

using System.Text.Json.Serialization;

namespace PowerSnapExtractor.Models;

public class PowerSnapData
{
    public Metadata? Metadata { get; set; }
    public PowerData? Power { get; set; }
    public AppPowerData? AppPower { get; set; }
    public CpuPowerManagementData? CpuPowerManagement { get; set; }
}

public class Metadata
{
    [JsonPropertyName("IntervalStartTimeStamp")]
    public string? StartTime { get; set; }

    [JsonPropertyName("IntervalDurationInSeconds")]
    public ulong? Duration { get; set; }

    [JsonPropertyName("DC")]
    public bool? IsDC { get; set; }

    [JsonPropertyName("SessionType")]
    public string? SessionType { get; set; }

    [JsonPropertyName("CurrentInstantaneousPowerMode")]
    public string? PowerMode { get; set; }
}

public class PowerData
{
    public PowerMetadata? Metadata { get; set; }

    [JsonPropertyName("EmiChannelsPowerInMilliwatts")]
    public List<EmiChannelPowerRecord>? EmiChannelsPower { get; set; }
}

public class AppPowerData
{
    public AppPowerMetadata? Metadata { get; set; }
    public List<AppPowerRecord>? AppPowerRecords { get; set; }
    public List<AppFocusRecord>? AppFocusRecords { get; set; }
}

public class PowerMetadata
{
    [JsonPropertyName("TotalPowerInMilliwatts")]
    public long? TotalPower { get; set; }

    [JsonPropertyName("CpuPowerInMilliwatts")]
    public ulong? CpuPower { get; set; }

    [JsonPropertyName("PackagePowerInMilliwatts")]
    public ulong? PackagePower { get; set; }

    [JsonPropertyName("GpuPowerInMilliwatts")]
    public ulong? GpuPower { get; set; }

    [JsonPropertyName("NpuPowerInMilliwatts")]
    public ulong? NpuPower { get; set; }
}

public class AppPowerMetadata
{
    [JsonPropertyName("TotalDisplayPowerSessionInMilliwatts")]
    public ulong? DisplayPowerSessionInMilliwatts { get; set; }

    [JsonPropertyName("TotalDisplayPowerMissedSessionsInMilliwatts")]
    public ulong? DisplayPowerMissedSessionsInMilliwatts { get; set; }
}

public class AppPowerRecord
{
    [JsonPropertyName("AppName")]
    public string? AppName { get; set; }

    [JsonPropertyName("AppPowerInMilliwatts")]
    public ulong? AppPower { get; set; }
}

public class AppFocusRecord
{
    [JsonPropertyName("AppName")]
    public string? AppName { get; set; }

    [JsonPropertyName("DisplayPowerInMilliwatts")]
    public ulong? DisplayPowerInMilliwatts { get; set; }

    [JsonPropertyName("PercentOfFocusPower")]
    public double? PercentOfFocusPower { get; set; }
}

public class EmiChannelPowerRecord
{
    [JsonPropertyName("ChannelName")]
    public string? ChannelName { get; set; }

    [JsonPropertyName("ChannelPowerInMilliwatts")]
    public ulong? ChannelPowerInMilliwatts { get; set; }
}

public class CpuPowerManagementData
{
    public CpuPowerManagementMetadata? Metadata { get; set; }
    public CpuPStateData? PState { get; set; }
}

public class CpuPowerManagementMetadata
{
    [JsonPropertyName("BigTotalCycles")]
    public ulong? BigTotalCycles { get; set; }

    [JsonPropertyName("LittleTotalCycles")]
    public ulong? LittleTotalCycles { get; set; }
}

public class CpuPStateData
{
    [JsonPropertyName("BigHighQosHistogram")]
    public string? BigHighQosHistogramRaw { get; set; }

    [JsonPropertyName("BigLowQosHistogram")]
    public string? BigLowQosHistogramRaw { get; set; }

    [JsonPropertyName("LittleHighQosHistogram")]
    public string? LittleHighQosHistogramRaw { get; set; }

    [JsonPropertyName("LittleLowQosHistogram")]
    public string? LittleLowQosHistogramRaw { get; set; }

    [JsonIgnore] public int[]? BigHighQosHistogram => ParseHistogram(BigHighQosHistogramRaw);
    [JsonIgnore] public int[]? BigLowQosHistogram => ParseHistogram(BigLowQosHistogramRaw);
    [JsonIgnore] public int[]? LittleHighQosHistogram => ParseHistogram(LittleHighQosHistogramRaw);
    [JsonIgnore] public int[]? LittleLowQosHistogram => ParseHistogram(LittleLowQosHistogramRaw);

    private static int[]? ParseHistogram(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
            return null;

        return csv
            .Split(',')
            .Select(v => int.TryParse(v, out int n) ? n : 0)
            .ToArray();
    }
}
