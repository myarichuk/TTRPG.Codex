using System.Reflection;
using System.Runtime.CompilerServices;
using System.Security.Claims;
using Bunit;
using Codex.Persistence;
using Codex.Runtime;
using Codex.Web.Components.Layout;
using Codex.Web.Services;
using Microsoft.AspNetCore.Components.Routing;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Codex.Tests.Components;

/// <summary>The shell looks for an unreadable AI key on every page change. That look is a nicety: a database that does not answer must not
/// end the reader's connection, and what they were typing with it.</summary>
public class AiKeyNoticeTests : ComponentTestBase
{
    /// <summary>Stands in for the circuit's: what an event handler nobody awaits lets out is thrown here, and in the app it ends the circuit.</summary>
    private sealed class Circuit : SynchronizationContext
    {
        public List<Exception> Unhandled { get; } = new();

        public override void Post(SendOrPostCallback d, object? state)
        {
            try { d(state); }
            catch (Exception ex) { Unhandled.Add(ex); }
        }
    }

    [Fact]
    public void ADatabaseErrorOnAPageChangeLeavesThePageStanding()
    {
        AddAuthorization().SetAuthorized("p1").SetClaims(new Claim(ClaimTypes.NameIdentifier, "p1"));
        var users = Substitute.For<IUserRepository>();
        users.GetUserByIdAsync("p1").Returns(Task.FromResult<UserDocument?>(null));
        Services.AddSingleton(users);
        // Asked only about a user there is none of.
        Services.AddSingleton((AiProviderService)RuntimeHelpers.GetUninitializedObject(typeof(AiProviderService)));
        var cut = Render<AiKeyNotice>();
        users.ClearReceivedCalls();
        users.GetUserByIdAsync("p1").ThrowsAsync(new InvalidOperationException("the database does not answer"));

        // Called as the navigation manager calls it; bUnit's own would run it where a thrown error is not seen.
        var handler = typeof(AiKeyNotice).GetMethod("OnLocationChanged", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var circuit = new Circuit();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(circuit);
        try
        {
            handler.Invoke(cut.Instance, new object?[] { null, new LocationChangedEventArgs("/somewhere", false) });
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }

        Assert.Contains(users.ReceivedCalls(), c => c.GetMethodInfo().Name == nameof(IUserRepository.GetUserByIdAsync));
        Assert.Empty(circuit.Unhandled);
    }
}
