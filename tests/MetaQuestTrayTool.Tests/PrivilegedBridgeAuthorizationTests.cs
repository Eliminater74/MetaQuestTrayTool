using System.Security.Principal;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Tests;

/// <summary>
/// SEC-010: the authorization rules, evaluated on synthetic identities. These prove the decision logic; the real
/// Windows enforcement (ACL, token capture) is exercised in PrivilegedBridgeTransportTests and, where an automated
/// test cannot create another user or session, in hardware acceptance HW-034.
/// </summary>
public class PrivilegedBridgeAuthorizationTests
{
    private static readonly SecurityIdentifier Owner = new("S-1-5-21-1000000000-2000000000-3000000000-1001");
    private static readonly SecurityIdentifier OtherUser = new("S-1-5-21-1000000000-2000000000-3000000000-1002");
    private static readonly BridgeTokenIdentity Backend = BridgeTestSupport.Identity(Owner, session: 1, integrity: IntegrityLevels.High, elevated: true);
    private static readonly Func<string?, bool> AnyImage = _ => true;

    private static BridgeClientRejection Evaluate(BridgeTokenIdentity? client, Func<string?, bool>? image = null, int identityError = 0) =>
        BridgeClientAuthorization.Evaluate(
            new BridgeClientFacts { Token = client, ProcessId = 77, ImagePath = @"C:\Program Files\MQT\MetaQuestTrayTool.exe", IdentityError = identityError },
            Backend,
            image ?? AnyImage);

    [Fact]
    public void TheSameUserInTheSameSessionAtMediumIntegrityIsAuthorized() =>
        Assert.Equal(BridgeClientRejection.None, Evaluate(BridgeTestSupport.Identity(Owner)));

    [Fact]
    public void AnElevatedClientOfTheSameUserIsAuthorized() =>
        Assert.Equal(BridgeClientRejection.None, Evaluate(BridgeTestSupport.Identity(Owner, integrity: IntegrityLevels.High, elevated: true)));

    [Fact]
    public void AnotherWindowsUserIsRefused() =>
        Assert.Equal(BridgeClientRejection.DifferentUser, Evaluate(BridgeTestSupport.Identity(OtherUser)));

    [Fact]
    public void AnAdministratorOfAnotherAccountIsRefused() =>
        Assert.Equal(BridgeClientRejection.DifferentUser, Evaluate(BridgeTestSupport.Identity(OtherUser, integrity: IntegrityLevels.High, elevated: true)));

    [Fact]
    public void SystemIsRefused() =>
        Assert.Equal(BridgeClientRejection.DifferentUser,
            Evaluate(BridgeTestSupport.Identity(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), session: 1, integrity: IntegrityLevels.System)));

    [Fact]
    public void AnotherSessionOfTheSameUserIsRefused() =>
        Assert.Equal(BridgeClientRejection.DifferentSession, Evaluate(BridgeTestSupport.Identity(Owner, session: 2)));

    [Theory]
    [InlineData(IntegrityLevels.Low)]
    [InlineData(IntegrityLevels.Untrusted)]
    [InlineData(IntegrityLevels.Medium - 1)]
    public void LowIntegrityClientsAreRefused(int integrity) =>
        Assert.Equal(BridgeClientRejection.LowIntegrity, Evaluate(BridgeTestSupport.Identity(Owner, integrity: integrity)));

    [Fact]
    public void AppContainerClientsAreRefused() =>
        Assert.Equal(BridgeClientRejection.AppContainer, Evaluate(BridgeTestSupport.Identity(Owner, appContainer: true)));

    [Fact]
    public void RestrictedTokensAreRefused() =>
        Assert.Equal(BridgeClientRejection.RestrictedToken, Evaluate(BridgeTestSupport.Identity(Owner, restricted: true)));

    [Fact]
    public void NetworkLogonsAreRefusedEvenForTheSameUser() =>
        Assert.Equal(BridgeClientRejection.NetworkLogon, Evaluate(BridgeTestSupport.Identity(Owner, network: true)));

    [Fact]
    public void AnonymousClientsAreRefused()
    {
        Assert.Equal(BridgeClientRejection.Anonymous, Evaluate(BridgeTestSupport.Identity(Owner, anonymous: true)));
        Assert.Equal(BridgeClientRejection.Anonymous, Evaluate(null, identityError: 1347));
    }

    [Fact]
    public void AClientWhoseTokenCannotBeReadIsRefused() =>
        Assert.Equal(BridgeClientRejection.IdentityUnavailable, Evaluate(null, identityError: 1368));

    [Fact]
    public void TheImageFilterIsAppliedLastAndOnlyAfterTheTokenPasses()
    {
        Assert.Equal(BridgeClientRejection.ImageNotAllowed, Evaluate(BridgeTestSupport.Identity(Owner), _ => false));
        // A wrong user is reported as such even when the image would also be refused.
        Assert.Equal(BridgeClientRejection.DifferentUser, Evaluate(BridgeTestSupport.Identity(OtherUser), _ => false));
    }

    [Fact]
    public void AClientClaimingToBeTheTrayByNameGainsNothing()
    {
        // Identity is the token; the client-supplied name and the (spoofable) process id never authorize.
        var facts = new BridgeClientFacts { Token = BridgeTestSupport.Identity(OtherUser), ProcessId = Environment.ProcessId, ImagePath = Environment.ProcessPath };
        Assert.Equal(BridgeClientRejection.DifferentUser, BridgeClientAuthorization.Evaluate(facts, Backend, AnyImage));
    }

    [Theory]
    [InlineData(@"C:\Program Files\MQT\MetaQuestTrayTool.exe", true)]
    [InlineData(@"C:\Program Files\MQT\overlay\MetaQuestTrayTool.Overlay.exe", true)]
    [InlineData(@"c:\program files\mqt\METAQUESTTRAYTOOL.EXE", true)]
    [InlineData(@"C:\Program Files\MQT\..\Evil\MetaQuestTrayTool.exe", false)]
    [InlineData(@"C:\Program Files\MQT-evil\MetaQuestTrayTool.exe", false)]
    [InlineData(@"C:\Program Files\MQT\payload.dll", false)]
    [InlineData(@"C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void TheImageFilterAcceptsOnlyExecutablesUnderTheAppFolder(string? path, bool allowed) =>
        Assert.Equal(allowed, BridgeClientAuthorization.UnderDirectory(@"C:\Program Files\MQT\")(path));

    [Fact]
    public void RefusalMessagesDescribeOnlyTheClient()
    {
        foreach (var rejection in Enum.GetValues<BridgeClientRejection>().Where(r => r != BridgeClientRejection.None))
        {
            var message = BridgeClientAuthorization.Describe(rejection);
            Assert.False(string.IsNullOrWhiteSpace(message));
            Assert.DoesNotContain("S-1-", message);
            Assert.DoesNotContain("pid", message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static BridgeEndpointFacts Endpoint(SecurityIdentifier? owner, int session = 1, string? image = @"C:\MQT\MetaQuestTrayTool.exe", int pid = 1234) => new()
    {
        Owner = owner,
        ServerSessionId = session,
        ServerImagePath = image,
        ServerProcessId = pid
    };

    [Fact]
    public void AnEndpointOwnedByAdministratorsIsAVerifiedElevatedBackend()
    {
        var (trust, reason) = BridgeEndpointVerifier.Evaluate(Endpoint(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null)),
            BridgeTestSupport.Identity(Owner), @"C:\MQT\MetaQuestTrayTool.exe");
        Assert.Equal(BridgeEndpointTrust.ElevatedBackend, trust);
        Assert.Contains("Administrators", reason);
    }

    [Fact]
    public void AnEndpointOwnedByTheUserIsAnUnelevatedBackend() =>
        Assert.Equal(BridgeEndpointTrust.UnelevatedBackend,
            BridgeEndpointVerifier.Evaluate(Endpoint(Owner), BridgeTestSupport.Identity(Owner), @"C:\MQT\MetaQuestTrayTool.exe").Trust);

    [Theory]
    [InlineData("other-owner")]
    [InlineData("no-owner")]
    [InlineData("other-session")]
    [InlineData("other-image")]
    [InlineData("unreadable-image")]
    [InlineData("no-pid")]
    public void AnythingElseIsUntrusted(string variant)
    {
        var admins = new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null);
        var endpoint = variant switch
        {
            "other-owner" => Endpoint(OtherUser),
            "no-owner" => Endpoint(null),
            "other-session" => Endpoint(admins, session: 2),
            "other-image" => Endpoint(admins, image: @"C:\Users\Public\squatter.exe"),
            "unreadable-image" => Endpoint(admins, image: null),
            _ => Endpoint(admins, pid: 0)
        };
        Assert.Equal(BridgeEndpointTrust.Untrusted,
            BridgeEndpointVerifier.Evaluate(endpoint, BridgeTestSupport.Identity(Owner), @"C:\MQT\MetaQuestTrayTool.exe").Trust);
    }

    [Fact]
    public void TheElevatedLayoutGivesClientsNoInstanceCreationRightAndDeniesTheNetworkFirst()
    {
        var sddl = BridgePipeSecurity.BuildSddl(BridgeEndpointLayout.ElevatedBackend, Owner);
        Assert.StartsWith("O:BAD:P(D;;GA;;;NU)", sddl);
        Assert.Contains($"(A;;0x120083;;;{Owner.Value})", sddl);
        Assert.EndsWith("S:(ML;;NWNR;;;ME)", sddl);
        Assert.DoesNotContain("WD", sddl);   // no Everyone
        Assert.DoesNotContain(";AN)", sddl); // no anonymous
        Assert.Equal(0u, 0x120083u & 0x4u); // FILE_CREATE_PIPE_INSTANCE is not in the client mask
    }

    [Fact]
    public void TheUnelevatedLayoutGrantsOnlyTheUserAndDeniesTheNetwork()
    {
        var sddl = BridgePipeSecurity.BuildSddl(BridgeEndpointLayout.UnelevatedBackend, Owner);
        Assert.Equal($"D:P(D;;GA;;;NU)(A;;GA;;;{Owner.Value})S:(ML;;NWNR;;;ME)", sddl);
    }

    [Fact]
    public void TheLayoutFollowsTheBackendToken()
    {
        Assert.Equal(BridgeEndpointLayout.ElevatedBackend, BridgePipeSecurity.LayoutFor(BridgeTestSupport.Identity(elevated: true)));
        Assert.Equal(BridgeEndpointLayout.UnelevatedBackend, BridgePipeSecurity.LayoutFor(BridgeTestSupport.Identity(elevated: false)));
    }

    [Fact]
    public void TheCurrentProcessTokenIsReadable()
    {
        var self = BridgeTokenInspector.CurrentProcess();
        Assert.Equal(WindowsIdentity.GetCurrent().User, self.User);
        Assert.Equal(System.Diagnostics.Process.GetCurrentProcess().SessionId, self.SessionId);
        Assert.True(self.IntegrityRid >= IntegrityLevels.Medium);
        Assert.False(self.NetworkLogon);
        Assert.False(self.Anonymous);
        Assert.DoesNotContain(Environment.UserName, self.Describe(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(IntegrityLevels.Untrusted, "Untrusted")]
    [InlineData(IntegrityLevels.Low, "Low")]
    [InlineData(IntegrityLevels.Medium, "Medium")]
    [InlineData(IntegrityLevels.MediumPlus, "Medium Plus")]
    [InlineData(IntegrityLevels.High, "High")]
    [InlineData(IntegrityLevels.System, "System")]
    public void IntegrityLevelsAreNamed(int rid, string name) => Assert.Equal(name, IntegrityLevels.Describe(rid));
}
