using System.Reflection;
using Microsoft.AspNetCore.DataProtection.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Parkin.Api.Domain.AccessEventAggregate;
using Parkin.Api.Domain.AccessGrantAggregate;
using Parkin.Api.Domain.ApiKeyAggregate;
using Parkin.Api.Domain.AuditAggregate;
using Parkin.Api.Domain.DriverAggregate;
using Parkin.Api.Domain.Exceptions;
using Parkin.Api.Domain.ParkingLotAggregate;
using Parkin.Api.Domain.ParkingSessionAggregate;
using Parkin.Api.Domain.ReservationAggregate;
using Parkin.Api.Infrastructure.Identity;

namespace Parkin.Api.Infrastructure.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) :
  IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options), IDataProtectionKeyContext
{
  public DbSet<DataProtectionKey> DataProtectionKeys => Set<DataProtectionKey>();
  public DbSet<ParkingLot> ParkingLots => Set<ParkingLot>();
  public DbSet<ParkingSpace> ParkingSpaces => Set<ParkingSpace>();
  public DbSet<AuditLogEntry> AuditLogEntries => Set<AuditLogEntry>();
  public DbSet<Driver> Drivers => Set<Driver>();
  public DbSet<Plate> Plates => Set<Plate>();
  public DbSet<AccessGrant> AccessGrants => Set<AccessGrant>();
  public DbSet<ApiKey> ApiKeys => Set<ApiKey>();
  public DbSet<Reservation> Reservations => Set<Reservation>();
  public DbSet<AccessEvent> AccessEvents => Set<AccessEvent>();
  public DbSet<ParkingSession> ParkingSessions => Set<ParkingSession>();

  protected override void OnModelCreating(ModelBuilder modelBuilder)
  {
    base.OnModelCreating(modelBuilder);
    modelBuilder.ApplyConfigurationsFromAssembly(Assembly.GetExecutingAssembly());
  }

  public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,
    CancellationToken cancellationToken = default)
  {
    try
    {
      return await base.SaveChangesAsync(acceptAllChangesOnSuccess, cancellationToken);
    }
    catch (DbUpdateException ex) when (ex.InnerException is PostgresException
      { SqlState: PostgresErrorCodes.UniqueViolation } postgresException)
    {
      throw new UniqueConstraintViolationException(postgresException.ConstraintName, ex);
    }
  }
}
