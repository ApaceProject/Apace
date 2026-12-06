using System.Text;
using System.Text.Json;
using Apace.ApiServer.Services;
using Apace.DB.Models.Player;

namespace Apace.Tests;

public sealed class FriendFacesTests
{
    private const string Eyes = "a0f263b3-e093-4c85-aadb-3759417898ff/d";
    private const string Hair = "2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/d";
    private const string Mouth = "2e4341c3-c014-4114-94b5-73968230aaaf/d";

    private static string? TypeOf(string id) => id switch
    {
        Eyes => "persona_eyes",
        Hair => "persona_hair",
        Mouth => "persona_mouth",
        _ => null,
    };

    private static PersonaProfiles Profiles(string selected, params (string Name, string Json)[] slots)
    {
        var profiles = new PersonaProfiles();
        profiles.Objects["personaProfile"] = JsonDocument.Parse(selected).RootElement.Clone();
        foreach ((string name, string json) in slots)
        {
            profiles.Objects[name] = JsonDocument.Parse(json).RootElement.Clone();
        }

        return profiles;
    }

    private const string PersonaSelected = """{"personaCollection":{"universalApp":[{"id":"00000000-0000-0000-0000-000000000000_","typeId":"skin","lastUsedPersonaSlot":"persona_profile_persona3"}]}}""";

    private const string Slot2 = """{"personaCollection":{"universalApp":[{"arm":"wide","skcol":"#ffb37b62","skin":false},{"id":"8f96d1f8-e9bb-40d2-acc8-eb79746c5d7c/d"},{"col":["#ff523d89","#0","#0","#0"],"id":"a0f263b3-e093-4c85-aadb-3759417898ff/d"},{"col":["#ff2f1f0f","#0","#0","#0"],"id":"2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/d"},{"col":["#0","#0","#ff774235","#0"],"id":"2e4341c3-c014-4114-94b5-73968230aaaf/d"}]}}""";

    private const string Slot3 = """{"personaCollection":{"universalApp":[{"arm":"slim","skcol":"#fff2dbbd","skin":true},{"col":["#ff236224","#0","#0","#0"],"id":"a0f263b3-e093-4c85-aadb-3759417898ff/d"},{"col":["#ffe89d4c","#0","#0","#0"],"id":"2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/d"}]}}""";

    [Fact]
    public void TheLastUsedPersonaSlotGivesTheColors()
    {
        FaceColors? colors = FriendFaces.ReadColors(Profiles(PersonaSelected, ("personaProfile2", Slot2), ("personaProfile3", Slot3)), TypeOf);

        Assert.NotNull(colors);
        Assert.Equal(0xF2DBBD, colors.Skin);
        Assert.Equal(0x236224, colors.Eyes);
        Assert.Equal(0xE89D4C, colors.Hair);
        Assert.Null(colors.Beard);
    }

    private const string BuiltInSelected = """{"personaCollection":{"universalApp":[{"id":"00000000-0000-0000-0000-000000000000_","isPlatformLocked":false,"isTitleLocked":false,"lastUsedPersonaSlot":"persona_profile_persona1","packId":"00000000-0000-0000-0000-000000000000","typeId":"skin"}]},"version":"0.0.1"}""";

    private const string BuiltInSlot1 = """{"personaCollection":{"universalApp":[{"arm":"slim","skcol":"#fff2dbbd","skin":false},{"id":"8f96d1f8-e9bb-40d2-acc8-eb79746c5d7c/d"},{"id":"1042557f-d1f9-44e3-ba78-f404e8fb7363/d"},{"id":"0948e089-6f9c-40c1-886b-cd37add03f69/d"},{"id":"96db6e5b-dc69-4ebc-bd36-cb1b08ffb0f4/d"},{"id":"80eda582-cda7-4fce-9d6f-89a60f2448f1/d"},{"col":["#0","#0","#ffefbbb1","#0"],"id":"83c940ce-d7b8-4603-8d73-c1234e322cce/d"},{"col":["#ff236224","#0","#0","#0"],"id":"a0f263b3-e093-4c85-aadb-3759417898ff/d"},{"col":["#ffe89d4c","#0","#0","#0"],"id":"70be0801-a93f-4ce0-8e3f-7fdeac1e03b9/d"},{"id":"cc0f5418-cdbf-baa2-6658-1d11cc586e7d"},{"id":"a21616a0-023d-f192-1dd0-b0632637b7fa"},{"id":"e0248c10-c675-5e58-7c50-47e2ebd5d980"}]},"version":"0.0.1"}""";

    [Fact]
    public void ThePiecesBuiltIntoTheAppGiveTheirOwnColors()
    {
        FaceColors? colors = FriendFaces.ReadColors(Profiles(BuiltInSelected, ("personaProfile1", BuiltInSlot1)));

        Assert.NotNull(colors);
        Assert.Equal(0xF2DBBD, colors.Skin);
        Assert.Equal(0xE89D4C, colors.Hair);
        Assert.Equal(0x236224, colors.Eyes);
        Assert.Equal(0xEFBBB1, colors.Mouth);
    }

    [Fact]
    public void AMissingSlotFallsBackToTheFirstStoredPersona()
    {
        FaceColors? colors = FriendFaces.ReadColors(Profiles(PersonaSelected, ("personaProfile2", Slot2)), TypeOf);

        Assert.NotNull(colors);
        Assert.Equal(0xB37B62, colors.Skin);
        Assert.Equal(0x523D89, colors.Eyes);
        Assert.Equal(0x2F1F0F, colors.Hair);
        Assert.Equal(0x774235, colors.Mouth);
    }

    [Fact]
    public void AClassicSkinOrNoPersonaGivesNoFace()
    {
        const string classic = """{"personaCollection":{"universalApp":[{"id":"5f2a3c1e-1111-2222-3333-444455556666_0","typeId":"skin","packId":"5f2a3c1e-1111-2222-3333-444455556666"}]}}""";

        Assert.Null(FriendFaces.ReadColors(Profiles(classic, ("personaProfile2", Slot2)), TypeOf));
        Assert.Null(FriendFaces.ReadColors(Profiles(PersonaSelected), TypeOf));
        Assert.Null(FriendFaces.ReadColors(new PersonaProfiles(), TypeOf));
    }

    [Fact]
    public void APlayerWithoutAStoredPersonaGetsTheFaceOfTheDefaultPersona()
    {
        FaceColors? colors = FriendFaces.ReadColors(Apace.ApiServer.Controllers.PlayfabApi.ObjectController.DefaultProfiles(), TypeOf);

        Assert.NotNull(colors);
        Assert.Equal(0xB37B62, colors.Skin);
        Assert.Equal(0x523D89, colors.Eyes);
        Assert.Equal(0x2F1F0F, colors.Hair);
        Assert.Equal(0x774235, colors.Mouth);
    }

    [Theory]
    [InlineData("2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/d")]
    [InlineData("2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/l/d")]
    [InlineData("2bb1473b-9a5c-4eae-9fd5-82302a6aa3da/r/d")]
    [InlineData("2bb1473b-9a5c-4eae-9fd5-82302a6aa3da")]
    [InlineData("not-a-piece/d")]
    public void PieceIdsWithAnySuffixResolveWithoutThrowing(string id)
    {
        Exception? thrown = Record.Exception(() => PersonaPieceTypes.TryResolvePiece(id, out _));

        Assert.Null(thrown);
    }

    [Fact]
    public void AFaceIsReusedForTenMinutesOrUntilThePersonaIsSaved()
    {
        string player = $"face-cache-{Guid.NewGuid():N}";
        Assert.False(FriendFaces.TryGetFresh(player, 1000, out _));

        string? model = FriendFaces.ModelFor(player, Apace.ApiServer.Controllers.PlayfabApi.ObjectController.DefaultProfiles(), 1000);

        Assert.True(FriendFaces.TryGetFresh(player, 1000 + 9 * 60_000, out string? cached));
        Assert.Equal(model, cached);
        Assert.False(FriendFaces.TryGetFresh(player, 1000 + 10 * 60_000, out _));
        FriendFaces.Forget(player);
        Assert.False(FriendFaces.TryGetFresh(player, 1000, out _));
    }

    [Theory]
    [InlineData("#ffb37b62", 0xB37B62)]
    [InlineData("#FF000000", 0x000000)]
    public void ColorsParseFromArgb(string value, int rgb)
        => Assert.Equal(rgb, FriendFaces.Color(value));

    [Theory]
    [InlineData("#0")]
    [InlineData("#00ffffff")]
    [InlineData("red")]
    [InlineData(null)]
    public void EmptyOrTransparentColorsAreIgnored(string? value)
        => Assert.Null(FriendFaces.Color(value));

    [Fact]
    public void NearestPicksAMatchingBlock()
    {
        Assert.Equal(("minecraft:concrete", 14), Pick(0x8E2121));
        Assert.Equal(("minecraft:wool", 0), Pick(0xFFFFFF));
        Assert.Equal(("minecraft:concrete", 15), Pick(0x000000));
    }

    private static (string, int) Pick(int rgb)
    {
        var block = FriendFaces.Nearest(rgb);
        return (block.Name, block.Data);
    }

    [Fact]
    public void TheModelIsAnEightBlockHeadWithTheFaceOnThePositiveZSide()
    {
        var colors = new FaceColors(0xB37B62, 0x2F1F0F, 0x2D2F8F, 0x8E2121, null);

        using var model = JsonDocument.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(FriendFaces.BuildModel(colors))));
        JsonElement root = model.RootElement;
        JsonElement chunk = Assert.Single(root.GetProperty("sub_chunks").EnumerateArray());
        string[] palette = [.. chunk.GetProperty("block_palette").EnumerateArray().Select(entry => $"{entry.GetProperty("name").GetString()}:{entry.GetProperty("data").GetInt32()}")];
        int[] blocks = [.. chunk.GetProperty("blocks").EnumerateArray().Select(value => value.GetInt32())];

        Assert.Equal(1, root.GetProperty("format_version").GetInt32());
        Assert.Equal(-1, chunk.GetProperty("position").GetProperty("x").GetInt32());
        Assert.Equal(-1, chunk.GetProperty("position").GetProperty("z").GetInt32());
        Assert.Equal("minecraft:air:0", palette[0]);
        Assert.Equal(4096, blocks.Length);
        Assert.Equal(512, blocks.Count(id => id != 0));

        string At(int x, int y, int z)
        {
            return palette[blocks[(x * 16 + y) * 16 + z]];
        }

        Assert.Equal("minecraft:air:0", At(7, 0, 15));
        Assert.Equal("minecraft:air:0", At(8, 8, 15));
        Assert.Equal("minecraft:concrete:11", At(10, 3, 15));
        Assert.Equal("minecraft:concrete:11", At(13, 3, 15));
        Assert.Equal("minecraft:concrete:14", At(11, 1, 15));
        Assert.Equal(palette[blocks[(8 * 16 + 7) * 16 + 8]], At(12, 7, 12));
        Assert.NotEqual(At(10, 3, 15), At(10, 3, 8));
    }
}
