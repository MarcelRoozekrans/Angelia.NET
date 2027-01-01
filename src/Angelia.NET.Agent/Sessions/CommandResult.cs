namespace Angelia.NET.Agent.Sessions;

/// <summary>How a command ended.</summary>
/// <param name="Code">Its exit code; 0 is success.</param>
/// <param name="Output">What it wrote.</param>
/// <param name="Error">What it wrote about errors. It can hold paths, so it is for the log of this machine only.</param>
/// <param name="Whole">Whether <paramref name="Output"/> is everything that it wrote. Without that, an empty output says nothing.</param>
/// <param name="ErrorWhole">The same for <paramref name="Error"/>.</param>
internal sealed record CommandResult(int Code, string Output, string Error, bool Whole, bool ErrorWhole);
