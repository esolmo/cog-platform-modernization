# Cog.Domain

Small shared library of common types for the COG .NET services: `Result` / `Result<T>` and
`PagedResult<T>` (namespace `Cog.Domain.Common`). Used by auth-service, betting-service and
casino-service. (`ICurrentUser`, which nothing used, was removed; services read the caller with
`CogPrincipal` from `shared/service-defaults`.)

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

## Testing

```bash
dotnet test shared/domain/tests/Cog.Domain.Tests.csproj --settings shared/domain/tests/coverage.runsettings --collect:"XPlat Code Coverage"
```

19 tests cover both results (with and without a value or code) and paging: rounding up,
nothing to page (no items, or a page size that is not positive), and the neighbours of the
first, middle, last and a page past the end. The tests are their own project under `tests/`;
`Cog.Domain.csproj` leaves that folder out. CI (`build-test-shared`) fails below 90% line or
branch coverage. Services' own coverage excludes `Cog.Domain`, so this is where it is measured.
