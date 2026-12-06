using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Realms.Infrastructure.Authentication;
using Realms.Infrastructure.Characters;
using Realms.Infrastructure.Economy;
using Realms.Infrastructure.Research;
using Realms.Infrastructure.Military;
using Realms.Infrastructure.World;
using Realms.Infrastructure.Administration;
using Realms.Infrastructure.Chat;

namespace Realms.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddRealmsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddSingleton(_ =>
        {
            var connectionString = configuration.GetConnectionString("GameDatabase")
                ?? Environment.GetEnvironmentVariable("REALMS_DATABASE");

            if (string.IsNullOrWhiteSpace(connectionString))
                throw new InvalidOperationException(
                    "Database connection is not configured. Set ConnectionStrings:GameDatabase or REALMS_DATABASE.");

            return NpgsqlDataSource.Create(connectionString);
        });

        services.AddSingleton<PasswordHasher<PasswordSubject>>();
        services.AddScoped<AccountAuthenticationService>();
        services.AddScoped<CharacterService>();
        services.AddScoped<CastleEconomyService>();
        services.AddScoped<AcademyResearchService>();
        services.AddScoped<TroopTrainingService>();
        services.AddScoped<ImmortalProgressionService>();
        services.AddScoped<ImmortalSkillUpgradeService>();
        services.AddScoped<ImmortalExperienceService>();
        services.AddScoped<TroopAllocationService>();
        services.AddScoped<HospitalService>();
        services.AddScoped<BattleReportService>();
        services.AddScoped<BattleCasualtyService>();
        services.AddScoped<MarchBattleService>();
        services.AddScoped<WorldMapService>();
        services.AddScoped<AdminService>();
        services.AddScoped<AdminBootstrapper>();
        services.AddScoped<ChatService>();
        return services;
    }
}
