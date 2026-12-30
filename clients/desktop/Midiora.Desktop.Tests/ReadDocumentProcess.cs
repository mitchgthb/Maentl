using System.Runtime.CompilerServices;
using Midiora.Desktop.Core.Documents;

namespace Midiora.Desktop.Tests;

/// <summary>Documents are read by a second process of the same program, and here that program is this test program.</summary>
internal static class ReadDocumentProcess
{
    [ModuleInitializer]
    internal static void Start() => DocumentProcess.RunIfAsked(Environment.GetCommandLineArgs());
}
