using FarmMonitoring.Application.Features.Consultations;
using FarmMonitoring.Application.Features.Auth;
using FarmMonitoring.Application.Features.TechnicalFees;
using FarmMonitoring.Application.Features.PublicInformation;
using FarmMonitoring.Application.Interfaces;
using FarmMonitoring.Application.Features.CropSeasons;
using FarmMonitoring.Application.Features.Rentals;
using FarmMonitoring.Application.Features.Alerts;
using FarmMonitoring.Application.Features.Equipment;
using FarmMonitoring.Application.Features.Sync;
using FarmMonitoring.Infrastructure.BackgroundJobs;
using FarmMonitoring.Infrastructure.Authentication;
using FarmMonitoring.Infrastructure.Persistence;
using FarmMonitoring.Infrastructure.Persistence.Repositories;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace FarmMonitoring.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, IConfiguration configuration, bool development = false,
        bool demonstrationEnvironment = false)
    {
        services.AddOptions<DatabaseOptions>()
            .Configure(options => options.ConnectionString = configuration.GetConnectionString("DefaultConnection") ?? "")
            .Validate(options => options.IsValid(), "ConnectionStrings:DefaultConnection requires a valid PostgreSQL connection with Host and Database.")
            .ValidateOnStart();

        services.AddOptions<JwtOptions>().Bind(configuration.GetSection(JwtOptions.SectionName))
            .Validate(x => x.IsValid(), "Configure Jwt__SecretKey with a unique signing key of at least 32 UTF-8 bytes, Jwt__Issuer and Jwt__Audience, access lifetime 1-60 minutes and refresh lifetime 1-90 days.")
            .ValidateOnStart();
        services.AddSingleton(TimeProvider.System);
        services.AddScoped<FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog.IDriverCatalogRepository, DriverCatalogRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.DeviceIntegration.DriverCatalog.DriverCatalogService>();
        services.AddScoped<IDeviceAuthenticator, DeviceAuthenticator>();
        services.AddDbContext<AppDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<IOptions<DatabaseOptions>>().Value.ConnectionString));
        services.AddScoped<IAuthRepository, AuthRepository>();
        services.AddScoped<IPasswordRecoveryRepository, PasswordRecoveryRepository>();
        services.AddScoped<AccountProvisioning>();
        services.AddSingleton<IAccountSetupToken, AccountSetupToken>();
        services.AddSingleton<IRecoveryCodeHasher, RecoveryCodeHasher>();
        services.AddSingleton<PasswordResetQueue>();
        services.AddSingleton<IPasswordResetQueue>(provider => provider.GetRequiredService<PasswordResetQueue>());
        services.AddHostedService<PasswordResetWorker>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddSingleton(new BoundaryRuntimeOptions(development));
        services.AddScoped<Mf01ScheduleRepository>();
        services.AddScoped<ConsultationRepository>();
        services.AddScoped<ISiteVisitRepository>(provider => provider.GetRequiredService<ConsultationRepository>());
        services.AddOptions<PayOsSettings>().Bind(configuration.GetSection("PayOS"))
            .Validate(x => x.IsValid(), "Configure PayOS__ClientId, PayOS__ApiKey and PayOS__ChecksumKey together. Checkout also requires HTTPS PayOS__ReturnUrl and PayOS__CancelUrl.")
            .ValidateOnStart();
        services.AddSingleton<IPayOsClient, PayOsSdkClient>();
        services.AddScoped<IPayOsRepository>(provider => provider.GetRequiredService<ConsultationRepository>());
        services.AddScoped<FarmMonitoring.Application.Features.Consultations.IOnlineReportRepository>(
            provider => provider.GetRequiredService<ConsultationRepository>());
        services.AddScoped<PayOsService>();
        services.AddScoped<SiteVisitService>();
        services.AddScoped(_ => configuration.GetSection("SiteVisitPricing").Get<SiteVisitPricingSettings>() ?? new SiteVisitPricingSettings());
        services.AddScoped<SiteVisitPricing>();
        services.AddScoped<ITravelFeePolicies, TravelFeePolicyRepository>();
        services.AddScoped<ITechnicalFeePolicies, TechnicalFeePolicyRepository>();
        services.AddScoped<IRentalDepositPolicies, RentalDepositPolicyRepository>();
        services.AddScoped<IConsultationRepository>(provider => provider.GetRequiredService<ConsultationRepository>());
        services.AddHostedService<ConsultationAssignmentWorker>();
        services.AddHostedService<Mf01ScheduleWorker>();
        services.AddScoped<IProposalRepository, ProposalRepository>();
        services.AddScoped<InstallationDossierRepository>();
        services.AddScoped<IInstallationDossierRepository>(provider => provider.GetRequiredService<InstallationDossierRepository>());
        services.AddScoped<DossierCustomerProvisioner>();
        services.AddScoped<FarmMonitoring.Application.Features.Consultations.InstallationDossierService>();
        services.AddScoped<IInstallationRepository, InstallationRepository>();
        services.AddScoped<IInstallationJobRepository, InstallationJobRepository>();
        services.AddScoped<IInstallationReportRepository, InstallationReportRepository>();
        services.AddScoped<IInstallationDeviceRepository, InstallationDeviceRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.Installations.IInstallationStockRepository, InstallationStockRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.Installations.IInstallationFieldRepository, InstallationFieldRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.Installations.IInstallationGroundTests, InstallationFieldRepository>();
        services.AddScoped<IRentalRepository, RentalRepository>();
        services.AddScoped<IRentalEntitlementRepository, RentalEntitlementRepository>();
        services.AddScoped<IRentalEntitlementService, RentalEntitlementService>();
        var allowDemonstration = development || demonstrationEnvironment;
        services.AddOptions<RentalDocumentSettings>()
            .Configure(options => options.Demonstration = allowDemonstration)
            .Bind(configuration.GetSection("RentalDocuments"))
            .PostConfigure(options => options.Demonstration &= allowDemonstration);
        services.AddScoped<ElectronicRentalRepository>();
        services.AddScoped<RentalRenewalRepository>();
        services.AddScoped<RentalRetrievalRepository>();
        services.AddScoped<RentalSupplementRepository>();
        services.AddScoped<IDeviceIncidentRepository, DeviceIncidentRepository>();
        services.AddScoped<IPublicContentRepository, PublicContentRepository>();
        services.AddScoped<IInventoryRepository, InventoryRepository>();
        services.AddScoped<ICropSupportRepository, CropSupportRepository>();
        services.AddScoped<ICropSeasonRepository, CropSeasonRepository>();
        services.AddScoped<IServiceJobRepository, ServiceJobRepository>();
        services.AddScoped<IMaintenanceScheduleRepository, MaintenanceScheduleRepository>();
        services.AddOptions<MaintenanceSchedulerSettings>().Bind(configuration.GetSection("MaintenanceScheduler"))
            .Validate(x => x.IntervalSeconds is >= 1 and <= 86400, "Maintenance scheduler interval must be between 1 and 86400 seconds.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<MaintenanceSchedulerSettings>>().Value);
        services.AddHostedService<MaintenanceSchedulerWorker>();
        services.AddScoped<IServiceReportRepository, ServiceReportRepository>();
        services.AddScoped<IServiceMaterialRepository, ServiceMaterialRepository>();
        services.AddScoped<IServiceReplacementRepository, ServiceReplacementRepository>();
        services.AddScoped<ServiceReplacementRepository>();
        services.AddScoped<IOperationsRepository, OperationsRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.TechnicalSupport.OperationsService>();
        services.AddOptions<RentalExpirationSettings>().Bind(configuration.GetSection("RentalExpiration"))
            .Validate(x => x.IntervalSeconds is >= 1 and <= 86400 && x.WarningDays is >= 0 and <= 365 && x.BatchSize is >= 1 and <= 1000,
                "Rental expiration interval, warning days or batch size is invalid.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<RentalExpirationSettings>>().Value);
        services.AddScoped<RentalExpirationService>();
        services.AddScoped<ZoneExpansionRepository>();
        services.AddScoped<CropConversionRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.Rentals.ICropConversionRepository>(s => s.GetRequiredService<CropConversionRepository>());
        services.AddScoped<FarmMonitoring.Application.Features.Rentals.IZoneExpansionRepository>(s => s.GetRequiredService<ZoneExpansionRepository>());
        services.AddHostedService<RentalExpirationWorker>();
        services.AddScoped<InstallationTestAttemptStore>();
        services.AddHostedService<InstallationTestDeadlineWorker>();
        services.AddScoped<IFarmAccessRepository, FarmAccessRepository>();
        services.AddScoped<IFarmRepository, FarmRepository>();
        services.AddScoped<ISensorRepository, SensorRepository>();
        services.AddScoped<IEquipmentRepository, EquipmentRepository>();
        services.AddScoped<IGatewayCredentialRepository, GatewayCredentialRepository>();
        services.AddScoped<IGatewayPairingRepository, GatewayPairingRepository>();
        services.AddScoped<IGatewaySensorRegistrationRepository, GatewaySensorRegistrationRepository>();
        services.AddScoped<IThresholdRepository, ThresholdRepository>();
        services.AddScoped<IMissionRepository, MissionRepository>();
        services.AddScoped<IUavServiceRepository, UavServiceRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.DeviceMedia.IDeviceMediaRepository,DeviceMediaRepository>();
        services.AddScoped<FarmMonitoring.Application.Features.DeviceMedia.DeviceMediaService>();
        services.AddScoped<FarmMonitoring.Application.Features.UavServices.UavServiceService>();
        services.AddOptions<UavVideoSettings>().Bind(configuration.GetSection("UavVideos"))
            .Validate(x => !string.IsNullOrWhiteSpace(x.Root) && !string.IsNullOrWhiteSpace(x.FfprobePath) && x.MaxBytes is > 0 and <= 104857600 && x.RetentionDays is >= 1 and <= 3650 && x.ProbeTimeoutSeconds is >= 1 and <= 600,"Invalid private UAV video storage settings.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<UavVideoSettings>>().Value);
        services.AddSingleton<IUavVideoStorage, UavVideoStorage>();
        services.AddScoped<IFlightTestRepository, FlightTestRepository>();
        services.AddScoped<ITelemetryRepository, TelemetryRepository>();
        services.AddScoped<ISyncRepository, SyncRepository>();
        services.AddScoped<IOfflineCollectionRepository, OfflineCollectionRepository>();
        services.AddSingleton<IOfflineSyncCryptography, OfflineSyncCryptography>();
        services.AddScoped<ISensorDataRepository, SensorDataRepository>();
        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IReportRepository, ReportRepository>();
        services.AddScoped<IAlertMonitoringRepository, AlertMonitoringRepository>();
        services.AddOptions<MonitoringSettings>().Bind(configuration.GetSection("Monitoring"))
            .Validate(x => x.IntervalSeconds is >= 1 and <= 86400 && x.GatewayOfflineMinutes is >= 1 and <= 525600 && x.UavLowBatteryPercent is >= 0 and <= 100,
                "Monitoring interval, gateway timeout and UAV battery threshold are out of range.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<MonitoringSettings>>().Value);
        services.AddHostedService<AlertMonitoringWorker>();
        services.AddOptions<EmailDeliverySettings>().Bind(configuration.GetSection("Email"))
            .Validate(x => x.IntervalSeconds is >= 1 and <= 86400 && x.BatchSize is >= 1 and <= 1000 && x.TimeoutSeconds is >= 1 and <= 300,
                "Email interval, batch size and timeout are out of range.").ValidateOnStart();
        services.AddSingleton(provider => provider.GetRequiredService<IOptions<EmailDeliverySettings>>().Value);
        services.AddOptions<SmtpOptions>().Bind(configuration.GetSection("Email"))
            .Validate(x => x.IsValid(), "Enabled email requires SMTP host, port, sender address and paired credentials.").ValidateOnStart();
        services.AddScoped<IEmailSender, SmtpEmailSender>();
        services.AddScoped<RentalPaymentEmailService>();
        services.AddScoped<IRentalPaymentEmailService>(sp => sp.GetRequiredService<RentalPaymentEmailService>());
        services.AddScoped<IEmailDeliveryRepository, EmailDeliveryRepository>();
        services.AddScoped<EmailDeliveryService>();
        services.AddHostedService<EmailDeliveryWorker>();
        services.AddSingleton<IPasswordService, PasswordService>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddScoped<DevelopmentAdminSeeder>();
        return services;
    }
}
