using Delobytes.App.Backend.Contracts.Authorization;
using Delobytes.App.Backend.Contracts.Errors;
using Delobytes.App.Backend.Contracts.Identity;
using Delobytes.App.Backend.Identity.Application.Interfaces;
using Delobytes.App.Backend.Identity.Application.Options;
using Delobytes.App.Backend.Identity.Domain.Entities;
using MediatR;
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
    private readonly IJwtTokenService _jwtTokenService;
    private readonly IUserAuthorizationCache _authorizationCache;
    private readonly MultitenancyOptions _options;
    private readonly TimeProvider _timeProvider;

    public CreateTenantCommandHandler(
        IUserRepository userRepository,
        ITenantRepository tenantRepository,
        ITenantMembershipRepository membershipRepository,
        IJwtTokenService jwtTokenService,
        IUserAuthorizationCache authorizationCache,
        IOptions<MultitenancyOptions> options,
        TimeProvider timeProvider)
    {
        _userRepository = userRepository;
        _tenantRepository = tenantRepository;
        _membershipRepository = membershipRepository;
        _jwtTokenService = jwtTokenService;
        _authorizationCache = authorizationCache;
        _options = options.Value;
        _timeProvider = timeProvider;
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
        _authorizationCache.Invalidate(request.UserId, tenant.Id);

        string token = _jwtTokenService.GenerateToken(request.UserId, tenant.Id, Role.Administrator);

        return new CreateTenantResponse
        {
            TenantId = tenant.Id,
            AccessToken = token,
        };
    }
}
