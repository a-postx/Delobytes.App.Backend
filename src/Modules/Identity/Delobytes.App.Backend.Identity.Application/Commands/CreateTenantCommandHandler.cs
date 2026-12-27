using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Contracts.Tenancy;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Delobytes.App.Backend.Identity.Application.Commands;

public class CreateTenantCommand : IRequest<CreateTenantResponse>
{
    public Guid UserId { get; set; }

    public string TenantName { get; set; } = default!;

    /// <summary>
    /// Gets or sets the current active tenant identifier.
    /// Required when creating additional tenant (must be Administrator).
    /// Null for first-time tenant creation.
    /// </summary>
    public Guid? CurrentTenantId { get; set; }

    /// <summary>
    /// Gets or sets the session switched to the new tenant during first-time tenant creation.
    /// Additional tenant creation keeps the current session tenant unchanged.
    /// </summary>
    public Guid? SessionId { get; set; }
}

public class CreateTenantResponse
{
    public Guid TenantId { get; set; }

    /// <summary>
    /// Gets or sets the JWT access token with tenant context.
    /// </summary>
    public string AccessToken { get; set; } = default!;
}

public class CreateTenantCommandHandler : IRequestHandler<CreateTenantCommand, CreateTenantResponse>
{
    private readonly IUserRepository _userRepository;
    private readonly ITenantRepository _tenantRepository;
    private readonly ITenantMembershipRepository _membershipRepository;
    private readonly ISessionService _sessionService;
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly IIdentityTransactionFactory _transactionFactory;
    private readonly ITenantPlanProvisioner _planProvisioner;
    private readonly MultitenancyOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<CreateTenantCommandHandler> _logger;

    public CreateTenantCommandHandler(
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        ITenantMembershipRepository membershipRepository,
        ISessionService sessionService,
        IJwtTokenService jwtTokenService,
        IUserAuthorizationCache authorizationCache,
        IIdentityTransactionFactory transactionFactory,
        ITenantPlanProvisioner planProvisioner,
        IOptions<MultitenancyOptions> options,
        TimeProvider timeProvider,
        ILogger<CreateTenantCommandHandler> logger)
    {
        _userRepository = userRepository;
        _tenantRepository = tenantRepository;
        _membershipRepository = membershipRepository;
        _sessionService = sessionService;
        _jwtTokenService = jwtTokenService;
        _authorizationCache = authorizationCache;
        _transactionFactory = transactionFactory;
        _planProvisioner = planProvisioner;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<CreateTenantResponse> Handle(CreateTenantCommand request, CancellationToken cancellationToken)
    {
        User? user = await _userRepository.FindByIdAsync(request.UserId, cancellationToken) ?? throw new AppException(IdentityErrorCodes.UserNotFound);

        int currentMembershipsCount = await _membershipRepository.CountActiveByUserAsync(request.UserId, cancellationToken);

        if (currentMembershipsCount >= _options.MaxTenantsPerUser)
        {
            throw new AppException(IdentityErrorCodes.TenantLimitReached);
        }

        // If user already has memberships, check they are Administrator in current tenant
        if (currentMembershipsCount > 0)
        {
            if (request.CurrentTenantId == null)
            {
                throw new AppException(IdentityErrorCodes.CurrentTenantRequired);
            }

            TenantMembership? currentMembership = await _membershipRepository
                .FindActiveByUserAndTenantAsync(request.UserId, request.CurrentTenantId.Value, cancellationToken) ?? throw new AppException(IdentityErrorCodes.MembershipNotFound);

            if (currentMembership.Role != Role.Administrator)
            {
                throw new AppException(ErrorCodes.Common.Forbidden);
            }
        }

        DateTimeOffset now = _timeProvider.GetUtcNow();

        // Only first-time tenant creation moves the session; creating another tenant from
        // inside the app keeps the user in the current tenant until an explicit switch.
        bool switchSession = currentMembershipsCount == 0 && request.SessionId.HasValue;

        await using IIdentityTransaction transaction = await _transactionFactory.BeginAsync(cancellationToken);
        try
        {
            Tenant tenant = new Tenant
            {
                Id = EntityId.New(),
                Name = request.TenantName,
                CreatedAt = now,
                IsActive = true,
                MaxBackgroundJobsParallelism = _options.DefaultMaxBackgroundJobsParallelism,
            };

            _tenantRepository.Add(tenant);

            TenantMembership membership = new TenantMembership
            {
                Id = EntityId.New(),
                UserId = request.UserId,
                TenantId = tenant.Id,
                Role = Role.Administrator,
                CreatedAt = now,
                IsActive = true,
            };

            _membershipRepository.Add(membership);

            // Both repositories share the same DbContext unit of work,
            // so one SaveChanges call persists both the tenant and the membership.
            await _tenantRepository.SaveChangesAsync(cancellationToken);

            if (switchSession)
            {
                bool changed = await _sessionService.ChangeTenantAsync(
                    request.SessionId!.Value,
                    request.UserId,
                    tenant.Id,
                    cancellationToken);

                if (!changed)
                {
                    throw new AppException(IdentityErrorCodes.SessionInvalid);
                }
            }

            await transaction.CommitAsync(cancellationToken);
            _authorizationCache.Invalidate(request.UserId, tenant.Id);

            try
            {
                await _planProvisioner.AssignDefaultPlanAsync(tenant.Id, cancellationToken);
            }
            catch (Exception ex)
            {
                // Entitlements resolve the default plan as a fallback, so a billing outage must not
                // report tenant creation as failed after the tenant was already committed.
                _logger.LogError(
                    ex,
                    "Failed to assign the default billing plan to tenant {TenantId}.",
                    tenant.Id);
            }

            string token = switchSession
                ? _jwtTokenService.GenerateToken(request.UserId, tenant.Id, Role.Administrator, request.SessionId)
                : _jwtTokenService.GenerateToken(request.UserId, tenant.Id, Role.Administrator);

            return new CreateTenantResponse
            {
                TenantId = tenant.Id,
                AccessToken = token,
            };
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }
}
