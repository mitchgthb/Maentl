namespace BL.Access
{
    /// <summary>Open live connections (the web app's event stream) of a person, which outlive a single request.</summary>
    public interface ILiveSessions
    {
        /// <summary>Closes them at once. Called after the person's sessions were ended in the database.</summary>
        void End(Guid userId);
    }
}
