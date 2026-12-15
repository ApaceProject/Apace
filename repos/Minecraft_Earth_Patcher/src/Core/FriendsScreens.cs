namespace MCEPatcher.Core;

public static class FriendsScreens
{
    public const string FriendsOnlineButtonName = "button.friends_online";
    public const string FriendsPageScreenName = "genoa_gps_buildplates.gps_friends_page_screen";
    public const string FriendsLiveScreenName = "genoa_gps_buildplates.gps_friends_live_screen";

    private const long AndroidExtendedEnd = 0x07002000;
    private const long IosFileBase = 0x100000000;

    private sealed record Site(string Name, long Offset, string Expected, string Patched);

    private sealed record Block(string Name, long Offset, byte[] Data);

    private static readonly Site[] AndroidSites =
    [
        new("buildplates screen name", 0x2536D30, "685F01D0", "F4262B95"),
        new("buildplates path suffix", 0x4189C1C, "288C8E52", "C1DBB994"),
        new("buildplates path suffix high half", 0x4189C20, "A86CAE72", "1F2003D5"),
        new("friends button handler", 0x2F2CD94, "C483DC97", "FB4E0395"),
        new("adventure crystals button registration", 0x2DDE164, "814DCC97", "178A0895"),
        new("buildplate build row lookup", 0x2F1C808, "9408D997", "FE900395"),
        new("buildplate play row lookup", 0x2F1D090, "7206D997", "DF8E0395"),
        new("buildplate edit name prefill", 0x2F1DE30, "82028052", "02008052"),
        new("buildplate edit name done callback", 0x2F1DFA8, "080440F9", "568B0315"),
        new("buildplates path terminator", 0x4189C38, "FF570639", "72DCB994"),
    ];

    private static readonly Block[] AndroidBlocks =
    [
        new("friends page screen name", 0x7000800, ScreenName(FriendsPageScreenName)),
        new("friends online screen name", 0x7000830, ScreenName(FriendsLiveScreenName)),
        new("friends online button name", 0x7000860, Convert.FromHexString("2A627574746F6E2E667269656E64735F6F6E6C696E650000")),
        new("screen name selection", 0x7000900, Convert.FromHexString(
            "E92BBFA9A9BFFF902AF14FB92AF50FB93FF10FB93FF90FB92809FF900A0100340800009008951491298C8E52A9ECAD724901094A" +
            "4900003508C10091E92BC1A8C0035FD6")),
        new("friends screen entry", 0x7000980, Convert.FromHexString(
            "090140F92A99FFD04AC13D912B8C8E52ABECAC723F010AEB41000054ABECAD72A9BFFF902BF10FB9F034D916")),
        new("friends online button registration", 0x70009C0, Convert.FromHexString(
            "FD7BBAA9FD030091F35301A9F30300AA66C3C39609000090298121912A2D40A9EA2F02A92A0940F9EA1B00F9E1830091E00313AA" +
            "1BC2C396E103002A289AFFB008A12991E8CF03A9F4E30091F42F00F9E2E30091E00313AA54C3C396E02F40F99F0200EBC0000054" +
            "000100B4080040F9081540F900013FD604000014080040F9081140F900013FD6F35341A9FD7BC6A8C0035FD6")),
        new("path suffix selection", 0x7000B20, Convert.FromHexString(
            "E92BBFA9A9BFFF9028F94FB9480100343FF90FB92AF54FB9298C8E52A9ECAC724901094A09010034E8030AAAC800003503000014" +
            "28F54FB968000035288C8E52A86CAE72E92BC1A8C0035FD6")),
        new("friends page row action", 0x7000C00, Convert.FromHexString(
            "ED0313AA4C0C805203000014ED0314AA0C0E8052A9BFFF902AF54FB92B8C8E52ABECAC725F010B6BC10500543FFC3F7148050054" +
            "FD7BBDA9FD030091E80701A9EC3702A98577D596E80B40F90901403929020034EC2340B99F890171A1000054096540B929250051" +
            "3F0500712903005409E1403989000036002540F9E1A37B96E80B40F90981403969000036001940F9DCA37B96E80741A9EC3742A9" +
            "A9BFFF902E2C0853CE8501118C210E2A2E1C0453CE8501118C410E2A2E0C0012CE8501118C610E2A2CF90FB9BFA126391F010039" +
            "FD7BC3A8C0035FD61F010039C0035FD65E77D516")),
        new("player search text capture", 0x7000D00, Convert.FromHexString(
            "080440F9A9BFFF902AF54FB92B8C8E52ABECAC725F010B6B210500540A4126914B0140398B0000376C7D01534D05009103000014" +
            "4C0540F94D0940F92E853F91EF030EAAEC0200B4F0010ECB1F2A00F182020054B01540388C0500D1111E06533F0A007100FFFF54" +
            "110601513F66007129010054118601513F660071E900005411C200513F26007189000054B00580520200001410820011F0150038" +
            "EAFFFF17F0010ECBD00000B430813F39CB2C8D52CB8DAC722BF90FB91FA126399374FC16")),
        new("player search path query", 0x7000E00, Convert.FromHexString(
            "FF570639A9BFFF9030817F39700200343F813F39EA4706914A0140B9CB2C8D52CB8DAC725F010B6B810100542C853F91ED570691" +
            "EE03102A8F154038AF150038CE050071A1FFFF54BF01003910320011107A1F53F0230639C0035FD6")),
    ];

    private static readonly Site[] IosSites =
    [
        new("buildplates screen name", 0x1013F1DAC - IosFileBase, "C86D01F0", "3518C094"),
        new("buildplates path suffix", 0x101ED894C - IosFileBase, "288C8E52", "DD7C9494"),
        new("buildplates path suffix high half", 0x101ED8950 - IosFileBase, "A86CAE72", "1F2003D5"),
        new("friends button handler", 0x10158D2D8 - IosFileBase, "EB920494", "0AABB994"),
        new("adventure crystals button registration", 0x10143115C - IosFileBase, "BB54B997", "791BBF94"),
        new("buildplate build row lookup", 0x10157BFF8 - IosFileBase, "DDFC0094", "46EFB994"),
        new("buildplate play row lookup", 0x10157CA78 - IosFileBase, "3DFA0094", "A9ECB994"),
        new("buildplate edit name prefill", 0x10157DA2C - IosFileBase, "21742091", "21C42091"),
        new("buildplate edit name cancel exit", 0x10157DBD8 - IosFileBase, "C8020035", "88030035"),
        new("buildplate edit name done callback", 0x10157DBDC - IosFileBase, "080440F9", "09E8B914"),
        new("buildplates path terminator", 0x101ED8968 - IosFileBase, "FFD30539", "9E94DA97"),
        new("player search path query", 0x10157DBE0 - IosFileBase, "01012591C061019000C82091E8230091C5DBA194BBEA1A9480010034E87FC039E90740F91F010071E823009124B1889A225F01D042A42991E0031C32E1031F3243178052B2EA1A94E87FC039A800F837FD7B43A9F44F42A9", "FFD3053909AA01D030817F39500200343F813F39EAC305914A0140B9CB2C8D52CB8DAC725F010B6B610100542C853F91EDD30591EE03102A8F154038AF150038CE050071A1FFFF54BF01003910320011F0FF0539C0035FD6"),
    ];

    private static readonly Block[] IosBlocks =
    [
        new("friends page screen name", 0x1043F7E00 - IosFileBase, ScreenName(FriendsPageScreenName)),
        new("friends online screen name", 0x1043F7E30 - IosFileBase, ScreenName(FriendsLiveScreenName)),
        new("friends online button name", 0x1043F7E60 - IosFileBase, Convert.FromHexString("627574746F6E2E667269656E64735F6F6E6C696E65000015")),
        new("screen name selection", 0x1043F7E80 - IosFileBase, Convert.FromHexString(
            "E92BBFA9493600902AF14FB92AF50FB93FF10FB93FF90FB9A8EDFFB00A0100340800009008A11E91298C8E52A9ECAD724901094A" +
            "4900003508C10091E92BC1A8C0035FD6")),
        new("friends screen entry", 0x1043F7F00 - IosFileBase, Convert.FromHexString(
            "090140F90A0800F04AC10B912B8C8E52ABECAC723F010AEB41000054ABECAD72493600902BF10FB9FFE74A17")),
        new("friends online button registration", 0x1043F7F40 - IosFileBase, Convert.FromHexString(
            "FD7BBAA9FD030091F35301A9F30300AA3E39FA9609000090298139912A2D40A9EA2F02A92A0940F9EA1B00F9E1830091E00313AA" +
            "F737FA96E103002A080900D008411C91E8CF03A9F4E30091F42B00F9E2E30091E00313AA2C39FA96E02B40F99F0200EBC0000054" +
            "000100B4080040F9081540F900013FD604000014080040F9081140F900013FD6F35341A9FD7BC6A8C0035FD6")),
        new("path suffix selection", 0x1043F7CC0 - IosFileBase, Convert.FromHexString(
            "E92BBFA94936009028F94FB9480100343FF90FB92AF54FB9298C8E52A9ECAC724901094A09010034E8030AAAC800003503000014" +
            "28F54FB968000035288C8E52A86CAE72E92BC1A8C0035FD6")),
        new("friends page row action", 0x1043F7D10 - IosFileBase, Convert.FromHexString(
            "ED0314AA4C0C805203000014ED0314AA0C0E8052493600902AF54FB92B8C8E52ABECAC725F010B6BC10500543FFC3F7148050054" +
            "FD7BBDA9FD030091E80701A9EC3702A9860D4797E80B40F90901403929020034EC2340B99F890171A1000054096540B929250051" +
            "3F05007129030054093DC1398900F836001D40F97FF3E797E80B40F909DDC0396900F836001140F97AF3E797E80741A9EC3742A9" +
            "493600902E2C0853CE8501118C210E2A2E1C0453CE8501118C410E2A2E0C0012CE8501118C610E2A2CF90FB9BF6125391F010039" +
            "FD7BC3A8C0035FD61F010039C0035FD65F0D4717")),
        new("player search text capture", 0x1043F7C00 - IosFileBase, Convert.FromHexString(
            "080440F9493600902AF54FB92B8C8E52ABECAC725F010B6B210500540A0125914B5DC0398B00F8376C1D0012ED030AAA03000014" +
            "4D0140F94C0540F92E853F91EF030EAAEC0200B4F0010ECB1F2A00F182020054B01540388C0500D1111E06533F0A007100FFFF54" +
            "110601513F66007129010054118601513F660071E900005411C200513F26007189000054B00580520200001410820011F0150038" +
            "EAFFFF17F0010ECBD00000B430813F39CB2C8D52CB8DAC722BF90FB91F612539E3174617")),
    ];

    public static void PatchLibgenoa(string libgenoaPath)
    {
        if (new FileInfo(libgenoaPath).Length < AndroidExtendedEnd)
        {
            throw new InvalidDataException($"'{Path.GetFileName(libgenoaPath)}' is not extended, the friends screens need the extended code area");
        }

        Apply(libgenoaPath, AndroidSites, AndroidBlocks, 0xFF);
    }

    public static void PatchExecutable(string exePath)
        => Apply(exePath, IosSites, IosBlocks, 0x00);

    private static byte[] ScreenName(string name)
    {
        if (name.Length != 45)
        {
            throw new InvalidOperationException($"Screen name '{name}' must be 45 characters long");
        }

        byte[] data = new byte[name.Length + 1];
        System.Text.Encoding.ASCII.GetBytes(name, data);
        return data;
    }

    private static void Apply(string path, Site[] sites, Block[] blocks, byte fill)
    {
        string fileName = Path.GetFileName(path);
        using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var writes = new List<(long Offset, byte[] Data)>();

        foreach (var block in blocks)
        {
            byte[] actual = Read(stream, block.Offset, block.Data.Length);
            if (actual.SequenceEqual(block.Data))
            {
                continue;
            }

            if (actual.Any(value => value != fill))
            {
                throw new InvalidDataException($"The area for the {block.Name} at 0x{block.Offset:X} in '{fileName}' is already in use (found {Convert.ToHexString(actual)}), the binary may be different from the supported version");
            }

            writes.Add((block.Offset, block.Data));
        }

        foreach (var site in sites)
        {
            byte[] expected = Convert.FromHexString(site.Expected);
            byte[] patched = Convert.FromHexString(site.Patched);
            byte[] actual = Read(stream, site.Offset, expected.Length);
            if (actual.SequenceEqual(patched))
            {
                continue;
            }

            if (!actual.SequenceEqual(expected))
            {
                throw new InvalidDataException($"Unexpected bytes at the {site.Name} 0x{site.Offset:X} in '{fileName}' (found {Convert.ToHexString(actual)}, expected {site.Expected}), the binary may be different from the supported version");
            }

            writes.Add((site.Offset, patched));
        }

        foreach (var (offset, data) in writes)
        {
            stream.Seek(offset, SeekOrigin.Begin);
            stream.Write(data);
        }
    }

    private static byte[] Read(FileStream stream, long offset, int length)
    {
        byte[] buffer = new byte[length];
        stream.Seek(offset, SeekOrigin.Begin);
        stream.ReadExactly(buffer);
        return buffer;
    }
}
