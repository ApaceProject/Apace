using Apace.DB.Models.Player;

namespace Apace.DB;

public static class TutorialReset
{
    public static EarthDB.Query Query(string playerId)
        => new EarthDB.Query(true)
            .Get("tokenClaims", playerId, typeof(TokenClaims))
            .Get("tokens", playerId, typeof(Tokens))
            .Then(results =>
            {
                TokenClaims tokenClaims = results.Get<TokenClaims>("tokenClaims");
                Tokens tokens = results.Get<Tokens>("tokens");
                tokenClaims.ResetOobe();
                tokens.RemoveOobeTokens();
                return new EarthDB.Query(true)
                    .Update("tokenClaims", playerId, tokenClaims)
                    .Update("tokens", playerId, tokens);
            });
}
