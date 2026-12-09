using AutoMapper;
using BettingService.Models.Responses;
using BettingService.Entities;

namespace BettingService.Mapping;

public class BettingMappingProfile : Profile
{
    public BettingMappingProfile()
    {
        // Wager times are stored in UTC, and SQL Server hands them back without a kind: say so, or
        // the JSON carries no offset and a browser reads them as its own local time.
        CreateMap<Wager, WagerResponse>()
            .ForMember(d => d.CustomerLoginName, o => o.MapFrom(s => s.CustomerLoginName))
            .ForMember(d => d.CreatedAt, o => o.MapFrom(s => DateTime.SpecifyKind(s.CreatedAt, DateTimeKind.Utc)))
            .ForMember(d => d.GradedAt, o => o.MapFrom(s => s.GradedAt == null ? (DateTime?)null : DateTime.SpecifyKind(s.GradedAt.Value, DateTimeKind.Utc)));

        CreateMap<TeaserTerms, TeaserTermsResponse>()
            .ForMember(d => d.TeaserId, o => o.MapFrom(s => s.TeaserSpecId));
        CreateMap<TeaserPayout, TeaserPayoutResponse>();
        CreateMap<TeaserSpec, TeaserResponse>();
        CreateMap<TeaserSportRule, TeaserSportRuleResponse>();
        CreateMap<TeaserPayCardEntry, TeaserPayCardEntryResponse>();

        CreateMap<WagerItem, WagerItemResponse>()
            .ForMember(d => d.HomeTeam, o => o.MapFrom(s => s.GamePeriod != null && s.GamePeriod.Game != null ? s.GamePeriod.Game.HomeTeam : string.Empty))
            .ForMember(d => d.AwayTeam, o => o.MapFrom(s => s.GamePeriod != null && s.GamePeriod.Game != null ? s.GamePeriod.Game.AwayTeam : string.Empty))
            .ForMember(d => d.PeriodDescription, o => o.MapFrom(s => s.GamePeriod != null ? s.GamePeriod.PeriodDescription : string.Empty));

        // Game times are UTC too (the start a browser shows in its own time).
        CreateMap<Game, GameResponse>()
            .ForMember(d => d.SportName, o => o.MapFrom(s => s.SportType != null ? s.SportType.Name : string.Empty))
            .ForMember(d => d.GameDate, o => o.MapFrom(s => DateTime.SpecifyKind(s.GameDate, DateTimeKind.Utc)));

        CreateMap<GamePeriod, GamePeriodResponse>()
            .ForMember(d => d.Lines, o => o.MapFrom(s => s.LineSet));
        CreateMap<LineSet, LineSetResponse>();
        CreateMap<SportType, SportTypeResponse>();
    }
}
