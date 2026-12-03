using System.Reflection;

namespace Maentl.Infrastructure
{
    public static class BuildTime
    {
        /// <summary>
        /// True while the build runs the app to write the OpenAPI document (GetDocument.Insider).
        /// The app is never served in this mode, so no database or real signing keys are needed.
        /// </summary>
        public static bool GeneratingOpenApi { get; } =
            Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
    }
}
