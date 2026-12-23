using System.Runtime.CompilerServices;

// CloudL.Core 保留为兼容元包：所有旧公开类型都转发到拆分后的真实程序集。
// 已编译的消费方仍可通过 CloudL.Core 程序集名解析到这些类型；源码引用 CloudL.Core 包也会传递依赖四个新包。

// CloudL.Application
[assembly: TypeForwardedTo(typeof(CloudL.Application.ApplicationModule))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.DomainEvents.DomainEventDispatcher))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.DomainEvents.DomainEventDispatchOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Mapping.ICloudLMapper))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Mapping.MapsterFrameworkConfig))]

// CloudL.Application.Contracts
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.Dtos.PagedRequestDto))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.Dtos.PagedResponseDto<>))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.ICurrentUser))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.IHttpClientService))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.IJwtTokenService))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.ILoginAttemptGuard))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.IPasswordHasher))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.IServices.IRefreshTokenStore))]
[assembly: TypeForwardedTo(typeof(CloudL.Application.Contracts.Validation.ValidDateTimeAttribute))]

// CloudL.Domain
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Aggregates.IAggregateRoot))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.DomainEvents.IDomainEvent))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.DomainEvents.IDomainEventDispatcher))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.DomainEvents.IDomainEventHandler<>))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.IAuditable))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.AuditableEntity<>))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.AuditableEntity))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.BaseEntity))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.Entity))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Entities.Entity<>))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Repositories.IRepository<,>))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Repositories.IUnitOfWork))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Repositories.PagedResult<>))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.ValueObjects.ValueObject))]

// CloudL.Domain.Shared
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Constants.AppConstants))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Constants.ErrorCodes))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.BusinessConflictException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.BusinessException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.ConcurrencyConflictException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.DownstreamServiceException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.DownstreamTimeoutException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.ForbiddenBusinessException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.NotFoundException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.TooManyRequestsException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Exceptions.UnauthorizedBusinessException))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Persistence.NotPersistedAttribute))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Persistence.PersistenceProviderKind))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Persistence.PersistenceProvider))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Security.Sha256SaltedHash))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Time.TimeOptions))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Time.ICloudLClock))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Time.CloudLClock))]
[assembly: TypeForwardedTo(typeof(CloudL.Domain.Shared.Time.CloudLTime))]
