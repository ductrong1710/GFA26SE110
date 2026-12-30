namespace FarmMonitoring.Domain.Entities;

public sealed class ElectronicRental
{
    public int Id { get; set; }
    public int ProposalId { get; set; }
    public DeviceProposal Proposal { get; set; } = null!;
    public long DepositTransactionId { get; set; }
    public long RentalVnd { get; set; }
    public long DepositVnd { get; set; }
    public long CropFlexVnd { get; set; }
    public long BalanceVnd { get; set; }
    public string SnapshotJson { get; set; } = "";
    public string? TenantProfileJson { get; set; }
    public string? CancellationJson { get; set; }
    public int? RequestId { get; set; }
    public InstallationRequest? Request { get; set; }
    public int? AcceptanceId { get; set; }
    public int? RentalContractId { get; set; }
    public RentalContract? RentalContract { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? BalanceVerifiedAt { get; set; }
    public DateTimeOffset? BalanceConfigurationFailedAt { get; set; }
    public DateTimeOffset? ActivatedAt { get; set; }
    public DateTimeOffset? WarrantyEndsAt { get; set; }
    public byte[]? ActivationPdf { get; set; }
    public List<RentalDocument> Documents { get; set; } = [];
    public List<ElectronicRentalZone> Zones { get; set; } = [];
    public List<ElectronicRentalFarmSerial> FarmSerials { get; set; } = [];
}

public sealed class RentalTermsVersion
{
    public const int FirstWeekVideoPolicy = 1;

    public int VideoPolicyVersion { get; set; }
    [System.Text.Json.Serialization.JsonIgnore]
    public int? DepositPolicyVersionId { get; init; }
    public bool NonPaymentForfeiture { get; set; }
    public int Id { get; set; }
    public string Company { get; set; } = "";
    public string Address { get; set; } = "";
    public string TaxId { get; set; } = "";
    public string Representative { get; set; } = "";
    public string Contact { get; set; } = "";
    public string Terms { get; set; } = "";
    public int AuthorId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class RentalDocument
{
    public int Id { get; set; }
    public int ElectronicRentalId { get; set; }
    public int TermsVersionId { get; set; }
    public int Version { get; set; }
    public string Content { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public byte[] Pdf { get; set; } = [];
    public DateTimeOffset PublishedAt { get; set; }
    public int? AcceptedById { get; set; }
    public DateTimeOffset? AcceptedAt { get; set; }
    public string? Agreement { get; set; }
    public byte[]? ConfirmationPdf { get; set; }
    public DateTimeOffset? RevokedAt { get; set; }
    public int? RevokedById { get; set; }
    public string? RevocationReason { get; set; }
}

public sealed class ElectronicRentalZone
{
    public int Id { get; set; }
    public int ElectronicRentalId { get; set; }
    public int ZoneId { get; set; }
    public int SurveyZoneId { get; set; }
    public int Months { get; set; }
    public DateTimeOffset StartsAt { get; set; }
    public DateTimeOffset EndsAt { get; set; }
    public long CropFlexLimitVnd { get; set; }
    public ElectronicRental Rental { get; set; } = null!;
    public List<RentalInstalledSerial> Serials { get; set; } = [];
}

public sealed class RentalInstalledSerial
{
    public int Id { get; set; }
    public int RentalZoneId { get; set; }
    public int SetupId { get; set; }
    public int? RentalSupplementId { get; set; }
    public DateTimeOffset? EffectiveAt { get; set; }
    public InstallationDeviceSetup Setup { get; set; } = null!;
}

public sealed class ElectronicRentalFarmSerial
{
    public DateTimeOffset? EffectiveAt { get; set; }
    public int Id { get; set; }
    public int ElectronicRentalId { get; set; }
    public ElectronicRental Rental { get; set; } = null!;
    public int SetupId { get; set; }
    public InstallationDeviceSetup Setup { get; set; } = null!;
}
