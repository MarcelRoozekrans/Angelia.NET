using Xunit;

namespace Angelia.NET.Agent.Tests.Sessions;

/// <summary>The tests that change or read the environment of this process. They run one by one and after all others, because it is shared.</summary>
[CollectionDefinition(nameof(ChangesEnvironment), DisableParallelization = true)]
public sealed class ChangesEnvironment;
