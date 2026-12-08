using AlertsService.Entities;
using AlertsService.Services;
using FluentAssertions;

namespace AlertsService.Tests.Unit;

/// <summary>The legacy GET /gd filters: type codes to show, sports to hide.</summary>
public class AlertFilterParserTests
{
    [Theory]
    [InlineData("1,2,3", new[] { 1, 2, 3 })]
    [InlineData("1,", new[] { 1 })]
    [InlineData(" 13 , 4 ", new[] { 13, 4 })]
    [InlineData("1,1,2", new[] { 1, 2 })]
    [InlineData("0,-2,abc,7", new[] { 7 })]
    [InlineData("abc", new int[0])]
    [InlineData("", new int[0])]
    [InlineData("  ", new int[0])]
    [InlineData(null, new int[0])]
    public void ParseTypes_KeepsPositiveIntegersOnce(string? input, int[] expected) =>
        AlertFilterParser.ParseTypes(input).Should().Equal(expected);

    [Theory]
    [InlineData("nfl_game_1h", new[] { "NFLGAME1H" })]
    [InlineData(" NBA _ Game _ Game ,MLB_GAME_GAME", new[] { "NBAGAMEGAME", "MLBGAMEGAME" })]
    [InlineData("NFL_GAME_1H_EXTRA", new[] { "NFLGAME1H" })]
    [InlineData("NFL_GAME_1H,nfl_game_1h", new[] { "NFLGAME1H" })]
    [InlineData("NFL_GAME,NFL", new string[0])]
    [InlineData("__,,", new string[0])]
    [InlineData("", new string[0])]
    [InlineData(null, new string[0])]
    public void ParseExcludedSports_JoinsTheThreePartsUpperCased(string? input, string[] expected) =>
        AlertFilterParser.ParseExcludedSports(input).Should().Equal(expected);

    [Fact]
    public void AlertType_Values_MatchLegacyTypesFilter()
    {
        // Legacy JS flags: sG=1, sP=2, sF=3, sAL=4, sLG=6, sS=7, sA=13.
        ((int)AlertType.Straight).Should().Be(1);
        ((int)AlertType.Parlay).Should().Be(2);
        ((int)AlertType.Feeder).Should().Be(3);
        ((int)AlertType.ActionLine).Should().Be(4);
        ((int)AlertType.LiveGame).Should().Be(6);
        ((int)AlertType.Special).Should().Be(7);
        ((int)AlertType.Action).Should().Be(13);
    }
}
