using System.Runtime.CompilerServices;
using Bunit;

namespace Codex.Tests.Components;

/// <summary>
/// The default wait of the component tests' <c>WaitFor...</c>, in place of bUnit's 1 s. Some components do real work before they draw
/// (a system's archive is fetched, unpacked and checked), and a CI runner busy with the rest of the suite has taken over a second for
/// what is 50 ms alone. A passing wait returns as soon as it holds, so only a failing one takes longer.
/// </summary>
internal static class ComponentWait
{
    [ModuleInitializer]
    internal static void Set() => BunitContext.DefaultWaitTimeout = TimeSpan.FromSeconds(15);
}
