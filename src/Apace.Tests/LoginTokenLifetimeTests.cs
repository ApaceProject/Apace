using Apace.ApiServer;

namespace Apace.Tests;

public sealed class LoginTokenLifetimeTests
{
    [Fact]
    public void ANewConfigGivesTheUserTokenALongerLifeThanTheXboxTicket()
        => Assert.True(Config.Default.Login.UserTokenValidityMinutes > Config.Default.Login.XboxTokenValidityMinutes);
}
