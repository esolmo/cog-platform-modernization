# Cog.Domain

Small shared library of common types for the COG .NET services: `Result` / `Result<T>`,
`PagedResult<T>` and `ICurrentUser` (namespace `Cog.Domain.Common`). Used by auth-service,
betting-service and casino-service.

It used to hold entity classes too (`Customer`, `Agent`, `Wager`, ...). Those were removed in
review finding #20, phase 3 (`docs/plans/finding-20-single-source-of-truth.md`):

- Customers and agents belong to **accounts-service**; other services read them through its
  directory API (`shared/service-defaults/src/Directory`), never from a copy.
- The betting entities (games, lines, wagers, audit) belong to **betting-service** alone and
  live in `betting-service/src/Entities`.

Keep it that way: an entity belongs to the one service that owns its table. Put a type here only
if it carries no data of its own (results, paging, abstractions).

---

## Usage

### In a service's `.csproj`
```xml
<ItemGroup>
  <ProjectReference Include="..\..\shared\domain\Cog.Domain.csproj" />
</ItemGroup>
```

### In Docker builds
The `Dockerfile` for each service copies `shared/domain/` into the build context:
```dockerfile
COPY shared/domain/Cog.Domain.csproj shared/domain/
COPY auth-service/src/AuthService.csproj auth-service/src/
RUN dotnet restore auth-service/src/AuthService.csproj
COPY shared/domain/ shared/domain/
```

All service Dockerfiles must be built from the `modernization/` root directory, not from within the service directory.

---

## Design Conventions

- **No EF Core dependency.** Plain C# types only.
- **Nullable reference types** are enabled.
