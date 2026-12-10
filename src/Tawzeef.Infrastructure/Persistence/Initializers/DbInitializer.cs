using Microsoft.EntityFrameworkCore;
using Tawzeef.Domain.Common;
using Tawzeef.Domain.Contracts;
using Tawzeef.Domain.Entities.JobAdvertisements;
using Tawzeef.Domain.Entities.Offices;
using Tawzeef.Domain.Entities.Platform;

namespace Tawzeef.Infrastructure.Persistence.Initializers;

/// <summary>
/// Seeds the permission catalogue only. Creating the first SuperAdmin account is a deliberate
/// manual/out-of-band step (BACKEND_GUIDELINES.md §14 — no placeholder credential is ever seeded).
/// </summary>
public class DbInitializer(AppDbContext context) : IDbInitializer
{
    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await context.Database.MigrateAsync(ct);

        var existingCodes = await context.PermissionDefinitions.Select(p => p.Code).ToListAsync(ct);
        var missing = PermissionCatalogue.All.Where(p => !existingCodes.Contains(p.Code));

        foreach (var seed in missing)
        {
            context.PermissionDefinitions.Add(new PermissionDefinition
            {
                Code = seed.Code,
                Module = seed.Module,
                Action = seed.Action,
                Description = seed.Description,
            });
        }

        await context.SaveChangesAsync(ct);

        // El-Kedseen (2026-12-10): this copy serves ONE office and nobody can create offices
        // anymore (Application/Common/TheOffice.cs), so an empty database gets it here. Its name,
        // contact data and logo are edited from the app; its 3+3 packages are created on first use
        // (OfficeDefaultPackages). Never touches a database that already has an office.
        if (!await context.EmploymentOffices.AnyAsync(ct))
        {
            context.EmploymentOffices.Add(new EmploymentOffice
            {
                Id = Guid.NewGuid(),
                Name = "El-Kedseen Employment Office",
                ArName = "مكتب توظيف القديسين بسيدي بشر",
                Code = "ELKEDSEEN",
                Governorate = "الإسكندرية",
            });
            await context.SaveChangesAsync(ct);
        }

        var existingSettingKeys = await context.PlatformSettings.Select(s => s.Key).ToListAsync(ct);
        var missingSettings = PlatformSettingKeys.All.Where(s => !existingSettingKeys.Contains(s.Key));

        foreach (var seed in missingSettings)
        {
            context.PlatformSettings.Add(new PlatformSetting
            {
                Id = Guid.NewGuid(),
                Key = seed.Key,
                Value = seed.DefaultValue,
                Description = seed.Description,
            });
        }

        await context.SaveChangesAsync(ct);

        // Confirmed 2026-12-06 (product owner): every governorate/area dropdown shows exactly the
        // `egydata` package's data (EgyptGovernorateSeed/EgyptCitySeed are generated from it). So
        // this is a full sync, not insert-only: missing rows added, DisplayOrder set to the
        // package's order, rows the package has switched (back) on, anything else switched off.
        // Never deleted — profiles/ads store the name as text, so an old name stays readable there.
        await SyncGovernoratesAndCitiesAsync(ct);

        var existingCategoryNames = await context.JobCategories.Select(c => c.Name).ToListAsync(ct);
        var missingCategories = JobCategorySeed.Names.Where(n => !existingCategoryNames.Contains(n)).ToList();

        foreach (var name in missingCategories)
        {
            context.JobCategories.Add(new JobCategory
            {
                Id = Guid.NewGuid(),
                Name = name,
                DisplayOrder = JobCategorySeed.Names.ToList().IndexOf(name),
            });
        }

        await context.SaveChangesAsync(ct);

        // Confirmed 2026-12-02: JobTitleOption now hangs off the same JobCategory rows seeded just
        // above (JobTitleOption.cs's own doc comment) — no separate category table/seed anymore.
        var categoriesByName = await context.JobCategories.ToDictionaryAsync(c => c.Name, ct);
        var existingTitleOptionKeys = (await context.JobTitleOptions.Select(o => new { o.CategoryId, o.Name }).ToListAsync(ct))
            .Select(o => (o.CategoryId, o.Name)).ToHashSet();

        foreach (var (categoryName, optionNames) in JobTitleSeed.OptionsByCategory)
        {
            if (!categoriesByName.TryGetValue(categoryName, out var category)) continue;

            for (var i = 0; i < optionNames.Length; i++)
            {
                if (existingTitleOptionKeys.Contains((category.Id, optionNames[i]))) continue;
                context.JobTitleOptions.Add(new JobTitleOption
                {
                    Id = Guid.NewGuid(),
                    CategoryId = category.Id,
                    Name = optionNames[i],
                    DisplayOrder = i,
                });
            }
        }

        await context.SaveChangesAsync(ct);
    }

    private async Task SyncGovernoratesAndCitiesAsync(CancellationToken ct)
    {
        var governorateOrder = EgyptGovernorateSeed.Names
            .Select((name, index) => (name, index)).ToDictionary(x => x.name, x => x.index);
        // Active rows first, so if a name exists twice the one already in use stays on.
        var governorates = (await context.Governorates.ToListAsync(ct)).OrderByDescending(g => g.IsActive).ToList();
        var governoratesByName = new Dictionary<string, Governorate>();

        foreach (var governorate in governorates)
        {
            var inSeed = governorateOrder.TryGetValue(governorate.Name, out var order) && governoratesByName.TryAdd(governorate.Name, governorate);
            governorate.IsActive = inSeed;
            if (inSeed) governorate.DisplayOrder = order;
        }

        foreach (var (name, order) in governorateOrder)
        {
            if (governoratesByName.ContainsKey(name)) continue;
            var added = new Governorate { Id = Guid.NewGuid(), Name = name, DisplayOrder = order };
            context.Governorates.Add(added);
            governoratesByName[name] = added;
        }

        await context.SaveChangesAsync(ct);
        var cityOrder = new Dictionary<(Guid GovernorateId, string Name), int>();
        foreach (var (governorateName, cityNames) in EgyptCitySeed.CitiesByGovernorate)
        {
            if (!governoratesByName.TryGetValue(governorateName, out var governorate)) continue;
            for (var i = 0; i < cityNames.Length; i++) cityOrder.TryAdd((governorate.Id, cityNames[i]), i);
        }

        var cities = (await context.Cities.ToListAsync(ct)).OrderByDescending(c => c.IsActive).ToList();
        var existingCityKeys = new HashSet<(Guid, string)>();
        foreach (var city in cities)
        {
            var key = (city.GovernorateId, city.Name);
            var inSeed = cityOrder.TryGetValue(key, out var order) && existingCityKeys.Add(key);
            city.IsActive = inSeed;
            if (inSeed) city.DisplayOrder = order;
        }

        foreach (var ((governorateId, name), order) in cityOrder)
        {
            if (existingCityKeys.Contains((governorateId, name))) continue;
            context.Cities.Add(new City { Id = Guid.NewGuid(), GovernorateId = governorateId, Name = name, DisplayOrder = order });
        }

        await context.SaveChangesAsync(ct);
    }
}
