/// Selling plans through Apple's In-App Purchase. It isn't added to this app,
/// so the app sells nothing through Apple.
///
/// `bd add apple-billing` replaces this file with the real one. On a paid
/// BusinessDash plan it sells to everyone, on the free one to customers outside
/// the US App Store. Please don't edit it: the command only replaces a copy
/// that's as it came.
public enum AppleBilling {
    @MainActor
    public static func store() -> (any PlanStore)? { nil }
}
