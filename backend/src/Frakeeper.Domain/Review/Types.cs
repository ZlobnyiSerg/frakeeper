namespace Frakeeper.Domain.Review;

public enum Verdict { Highlight, Pick, Review, Alternative, Reject }
public enum GroupKind { Burst, Bracket, Uncertain }
public enum RelationState { Suggested, Confirmed, Dismissed }

public sealed record Metrics(double Sharpness, double Clipping, int Score, string Fingerprint);

/// <summary>Owner choices are independent of any algorithm or model revision.</summary>
public sealed record Choice(int Stars, Verdict? Verdict, string[] Tags, long? PrimaryAssetId, long? DisplayAssetId,
    long? GroupId, long? LeaderId);
