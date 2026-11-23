namespace Dispatch.Core.Cb;

/// <summary>One CB transmission: an invented handle and what they say.</summary>
public sealed record CbLine(string Handle, string Text);

/// <summary>What a burst suits: game, time of day ("night" | "morning" | "day" | "evening"), rain (wipers on), on a job.</summary>
public sealed record CbTags(string Game, string TimeBand, bool Rain, bool OnJob);

/// <summary>A short exchange on the CB. Bursts that call out to the driver or answer them are never saved for replay.</summary>
public sealed record CbBurst(CbTags Tags, IReadOnlyList<CbLine> Lines, bool CallsDriver = false, bool AnswersDriver = false);
