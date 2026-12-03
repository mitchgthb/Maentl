namespace BL
{
    public enum DomainErrorKind
    {
        /// <summary>The input is invalid or refers to something that does not exist for this user → 400.</summary>
        Invalid,

        /// <summary>The thing itself does not exist (or is not the caller's) → 404.</summary>
        NotFound,

        /// <summary>The thing exists but is in a state that does not allow this → 409.</summary>
        Conflict,

        /// <summary>The caller may not do this to this thing → 403.</summary>
        Forbidden,
    }

    /// <summary>A business-rule failure with a message that is safe to show to the user.</summary>
    public sealed class DomainException(DomainErrorKind kind, string message) : Exception(message)
    {
        public DomainErrorKind Kind { get; } = kind;

        public static DomainException NotFound(string what) => new(DomainErrorKind.NotFound, $"{what} not found.");
        public static DomainException Invalid(string message) => new(DomainErrorKind.Invalid, message);
        public static DomainException Conflict(string message) => new(DomainErrorKind.Conflict, message);
        public static DomainException Forbidden(string message) => new(DomainErrorKind.Forbidden, message);
    }
}
