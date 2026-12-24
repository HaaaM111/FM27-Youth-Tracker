namespace Fm27YouthTracker.Core;

public enum SnapshotFrequency
{
    Monthly,
    Season,
}

public sealed record PlayerRecord
{
    public long Uid { get; init; }
    public string Name { get; init; } = "";
    public string BirthDate { get; init; } = "";
    public int Age { get; init; }
    public string Position { get; init; } = "";
    public int Ca { get; init; }
    public int Pa { get; init; }
    public int PredictedCa { get; init; }
    public bool PaIsReal { get; init; }
    public int? CaStarMin { get; init; }
    public int? CaStarMax { get; init; }
    public IReadOnlyDictionary<string, int> Attributes { get; init; } = new Dictionary<string, int>();
}

public sealed record SnapshotInfo
{
    public string SnapshotId { get; init; } = "";
    public string CapturedAtUtc { get; init; } = "";
    public string Season { get; init; } = "";
    public string Trigger { get; init; } = "";
}

public sealed record SnapshotRow
{
    public string SnapshotId { get; init; } = "";
    public string CapturedAt { get; init; } = "";
    public string Season { get; init; } = "";
    public string Trigger { get; init; } = "";
    public long PlayerUid { get; init; }
    public string Name { get; init; } = "";
    public int Age { get; init; }
    public string Position { get; init; } = "";
    public int Ca { get; init; }
    public int Pa { get; init; }
    public int PredictedCa { get; init; }
}

public sealed record RosterEntry
{
    public long PlayerUid { get; init; }
    public string Name { get; init; } = "";
    public string BirthDate { get; init; } = "";
    public string FirstSeenSnapshot { get; init; } = "";
    public string LastSeenSnapshot { get; init; } = "";
    public int LastAge { get; init; }
    public string LastPosition { get; init; } = "";
    public int LastCa { get; init; }
    public int LastPa { get; init; }
    public int LastPredictedCa { get; init; }
    public string Status { get; init; } = "active";
}

public sealed record RankingRow
{
    public string SnapshotId { get; init; } = "";
    public long PlayerUid { get; init; }
    public string Name { get; init; } = "";
    public int Age { get; init; }
    public string Position { get; init; } = "";
    public int Ca { get; init; }
    public int Pa { get; init; }
    public int CaRank { get; init; }
    public int PaRank { get; init; }
    public int PredictedCa { get; init; }
}

public sealed record SnapshotApplyResult
{
    public int WrittenRows { get; init; }
    public int TotalSnapshotRows { get; init; }
    public int RankingRows { get; init; }
    public int RosterActive { get; init; }
    public int RosterDeparted { get; init; }
    public int RosterAdded { get; init; }
    public int RosterRemoved { get; init; }
}
