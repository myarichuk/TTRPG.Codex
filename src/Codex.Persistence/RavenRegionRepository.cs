using Codex.Rules;
using Codex.Runtime;
using Raven.Client.Documents;

namespace Codex.Persistence;

public class RegionRepository(RavenDbService dbService) : IRegionRepository
{
    public event Action<string>? PlacesChanged
    {
        add => dbService.PlacesChanged.Add(value);
        remove => dbService.PlacesChanged.Remove(value);
    }

    public async Task<IEnumerable<RegionDocument>> GetVisibleForCampaignAsync(CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var regions = await session.Query<RegionDocument, RegionsByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(r => r.CampaignId == access.CampaignId)
            .ToListAsync();

        if (access.IsDm)
        {
            return regions;
        }

        var owned = await OwnedActors.OfAsync(session, access);
        foreach (var region in regions)
        {
            region.Locations = ForPlayers(region.Locations, owned);
        }

        // A region with nothing revealed in it is the DM's planning (its name can be a spoiler, such as a quest's title),
        // so players see a region once one of its places is revealed.
        return regions.Where(r => r.Locations.Count > 0).ToList();
    }

    public async Task<RegionDocument?> GetAsync(string regionId, CampaignAccess access)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var region = await session.LoadAsync<RegionDocument>(regionId);
        if (region == null || region.CampaignId != access.CampaignId)
        {
            return null;
        }

        if (!access.IsDm)
        {
            region.Locations = ForPlayers(region.Locations, await OwnedActors.OfAsync(session, access));
            if (region.Locations.Count == 0) return null; // nothing revealed yet, as in GetVisibleForCampaignAsync
        }

        return region;
    }

    /// <summary>Whether players may see a place at all: the one rule for the places list and for maps' markers (MAPS_DESIGN.md 9.4).</summary>
    public static bool KnownToPlayers(LocationDocument location) => location.Visibility == ActorVisibility.Known;

    /// <summary>The places a player may see, each description without the blocks they may not read (see <see cref="SecretText"/>)
    /// and without a feature's notes.</summary>
    private static List<LocationDocument> ForPlayers(IEnumerable<LocationDocument> locations, IReadOnlySet<string> ownedActorIds) =>
        locations.Where(KnownToPlayers)
            .Select(l =>
            {
                l.Description = string.IsNullOrEmpty(l.Description) ? l.Description : SecretText.ForPlayers(l.Description, ownedActorIds);
                // The lock, the trap and what is inside are the DM's to tell (a revealed chest still hides its mimic).
                l.Feature = null;
                // The conditions a place can bring are the GM's preparation: a revealed place shows its description, never this list.
                l.Conditions = new List<string>();
                return l;
            })
            .ToList();

    public async Task<bool> SaveAsync(RegionDocument region, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        region.UpdatedAt = DateTime.UtcNow;
        await session.StoreAsync(region);
        await session.SaveChangesAsync();
        return true;
    }

    public async Task<bool> RenameAsync(string regionId, string name, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        return await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, async (session, region) =>
        {
            if (region.CampaignId != access.CampaignId) return false;
            region.Name = name.Trim();
            region.UpdatedAt = DateTime.UtcNow;
            await ForgetRemovedArtAsync(session, region);
            return true;
        });
    }

    public async Task<bool> SetKindAsync(string regionId, RegionKind kind, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        return await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, (_, region) =>
        {
            if (region.CampaignId != access.CampaignId) return Task.FromResult(false);
            region.Kind = kind;
            region.UpdatedAt = DateTime.UtcNow;
            return Task.FromResult(true);
        });
    }

    public async Task<bool> UpsertLocationAsync(string regionId, LocationDocument location, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        return await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, async (session, region) =>
        {
            if (region.CampaignId != access.CampaignId) return false;
            var index = region.Locations.FindIndex(l => l.Id == location.Id);
            if (index >= 0)
            {
                region.Locations[index] = location;
            }
            else
            {
                region.Locations.Add(location);
            }

            region.UpdatedAt = DateTime.UtcNow;
            await ForgetRemovedArtAsync(session, region);
            return true;
        });
    }

    public async Task<bool> PatchPlacedHazardAsync(string campaignId, string regionId, string locationId, Func<PlacedHazard, PlacedHazard?> change)
    {
        // One write under the repo's multi-writer rule (audit O1): the change is applied to a fresh load and saved under
        // optimistic concurrency, so a save that lands between our load and our save makes us reload and apply it again.
        var patched = false;
        var region = await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, doc =>
        {
            patched = false;
            var stored = doc.Locations.FirstOrDefault(l => l.Id == locationId)?.Feature;
            if (doc.CampaignId != campaignId || stored?.Hazard is not { } current) return;
            if (PlacedHazard.Tidy(change(current)) is not { } changed) return;
            stored.Hazard = changed;
            doc.UpdatedAt = DateTime.UtcNow;
            patched = true;
        });
        return region != null && patched;
    }

    public async Task<int> RemoveListedConditionAsync(string campaignId, string reference)
    {
        if (string.IsNullOrEmpty(campaignId) || string.IsNullOrEmpty(reference)) return 0;
        List<string> ids;
        using (var session = dbService.Store.OpenAsyncSession())
        {
            ids = (await session.Query<RegionDocument, RegionsByCampaignIndex>()
                .Customize(x => x.WaitForNonStaleResults())
                .Where(r => r.CampaignId == campaignId)
                .ToListAsync()).Where(r => r.Locations.Any(l => Lists(l, reference))).Select(r => r.Id).ToList();
        }

        var changed = 0;
        foreach (var id in ids)
        {
            var took = 0;
            await RavenUpdate.RunAsync<RegionDocument>(dbService, id, region =>
            {
                took = 0;
                if (region.CampaignId != campaignId) return;
                foreach (var place in region.Locations.Where(l => Lists(l, reference)))
                {
                    place.Conditions.RemoveAll(c => SameReference(c, reference));
                    took++;
                }
            });
            changed += took;
        }

        return changed;
    }

    /// <summary>Whether a list item and a reference name one campaign condition, as the engine tells entry ids apart (<see cref="CampaignConditions.SameId"/>), not by case alone.</summary>
    internal static bool SameReference(string? item, string reference) =>
        item != null && CampaignConditions.ListEntryId(item.Trim()) is { } id && CampaignConditions.ListEntryId(reference) is { } wanted && CampaignConditions.SameId(id, wanted);

    private static bool Lists(LocationDocument place, string reference) =>
        place.Conditions != null && place.Conditions.Any(c => SameReference(c, reference));

    public async Task<HazardPlacing> PlaceHazardIfNoneAsync(string regionId, string locationId, PlacedHazard hazard, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { IsDm: true } current || PlacedHazard.Tidy(hazard) is not { } tidy) return HazardPlacing.Refused;
        var result = HazardPlacing.Refused;
        await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, doc =>
        {
            result = HazardPlacing.Refused;
            var place = doc.Locations.FirstOrDefault(l => l.Id == locationId);
            if (doc.CampaignId != current.CampaignId || place == null) return;
            if (place.Feature?.Hazard is { } there)
            {
                result = there.Entry == tidy.Entry && there.IsHomebrew == tidy.IsHomebrew ? HazardPlacing.AlreadyThere : HazardPlacing.Taken;
                return;
            }

            place.Feature ??= new PlaceFeature();
            place.Feature.Hazard = tidy;
            doc.UpdatedAt = DateTime.UtcNow;
            result = HazardPlacing.Placed;
        });
        return result;
    }

    public async Task<bool> SetLocationVisibilityAsync(string regionId, string locationId, ActorVisibility visibility, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        return await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, (_, region) =>
        {
            var location = region.Locations.FirstOrDefault(l => l.Id == locationId);
            if (region.CampaignId != access.CampaignId || location == null) return Task.FromResult(false);
            location.Visibility = visibility;
            region.UpdatedAt = DateTime.UtcNow;
            return Task.FromResult(true);
        });
    }

    public async Task<RemovedLocation?> RemoveLocationAsync(string regionId, string locationId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return null;
        access = current;

        if (!access.IsDm)
        {
            return null;
        }

        RemovedLocation? removed = null;
        var saved = await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, async (session, region) =>
        {
            var location = region.Locations.FirstOrDefault(l => l.Id == locationId);
            if (region.CampaignId != access.CampaignId || location == null) return false;

            var moved = new List<string>();
            foreach (var child in region.Locations.Where(l => l.ParentId == locationId))
            {
                child.ParentId = location.ParentId;
                moved.Add(child.Id);
            }

            region.Locations.Remove(location);
            region.UpdatedAt = DateTime.UtcNow;
            await ForgetRemovedArtAsync(session, region);
            if (location.HasArt) region.RemovedArt[location.Id] = DateTime.UtcNow;
            removed = new RemovedLocation(location, moved);
            return true;
        });
        return saved ? removed : null;
    }

    public async Task<bool> MoveLocationAsync(string fromRegionId, string toRegionId, string locationId, string? newParentId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm || fromRegionId == toRegionId)
        {
            return false;
        }

        // Both regions and the maps that move or lose markers are saved together; a save that lands on any of them in between makes
        // the move start again from a fresh load, so a marker placed meanwhile is neither lost nor left behind.
        for (var attempt = 1; ; attempt++)
        {
            using var session = dbService.Store.OpenAsyncSession();
            session.Advanced.UseOptimisticConcurrency = true;
            var from = await session.LoadAsync<RegionDocument>(fromRegionId);
            var to = await session.LoadAsync<RegionDocument>(toRegionId);
            var place = from?.Locations.FirstOrDefault(l => l.Id == locationId);
            if (from == null || to == null || place == null || from.CampaignId != access.CampaignId || to.CampaignId != access.CampaignId)
            {
                return false;
            }

            if (newParentId != null && to.Locations.All(l => l.Id != newParentId))
            {
                return false;
            }

            // The place and everything inside it, parents first.
            var moving = new List<LocationDocument> { place };
            for (var i = 0; i < moving.Count; i++)
            {
                moving.AddRange(from.Locations.Where(l => l.ParentId == moving[i].Id && moving.All(m => m.Id != l.Id)));
            }

            if (moving.Any(l => l.HasArt))
            {
                return false;
            }

            place.ParentId = newParentId;
            foreach (var l in moving)
            {
                from.Locations.Remove(l);
                to.Locations.Add(l);
            }

            // Their own maps go with them; their markers come off the maps left behind (MAPS_DESIGN.md 9.2).
            await RavenMapRepository.MovePlacesAsync(session, fromRegionId, toRegionId, moving.Select(l => l.Id).ToHashSet(StringComparer.Ordinal));

            from.UpdatedAt = to.UpdatedAt = DateTime.UtcNow;
            try
            {
                await session.SaveChangesAsync();
                return true;
            }
            catch (Raven.Client.Exceptions.ConcurrencyException) when (attempt < 8)
            {
            }
        }
    }

    /// <summary>How long a deleted place's art is kept for Undo: well past the toast's twelve seconds.</summary>
    public static readonly TimeSpan RemovedArtKept = TimeSpan.FromHours(1);

    // Drops the art of places deleted longer ago than Undo can reach. Run on any change to the region, so nothing sweeps
    // on its own schedule.
    private static async Task ForgetRemovedArtAsync(Raven.Client.Documents.Session.IAsyncDocumentSession session, RegionDocument region)
    {
        foreach (var id in region.RemovedArt.Where(e => DateTime.UtcNow - e.Value > RemovedArtKept).Select(e => e.Key).ToList())
        {
            if (await session.Advanced.Attachments.ExistsAsync(region.Id, RavenMediaStore.LocationArtName(id)))
            {
                session.Advanced.Attachments.Delete(region, RavenMediaStore.LocationArtName(id));
            }

            region.RemovedArt.Remove(id);
        }
    }

    public async Task<bool> RestoreLocationAsync(string regionId, RemovedLocation removed, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        return await RavenUpdate.RunAsync<RegionDocument>(dbService, regionId, (_, region) =>
        {
            if (region.CampaignId != access.CampaignId || region.Locations.Any(l => l.Id == removed.Location.Id)) return Task.FromResult(false);

            // Art dropped since (an undo can't come this late, but a stale copy of the toast's action could) is gone for good.
            if (!region.RemovedArt.Remove(removed.Location.Id) && removed.Location.HasArt)
            {
                removed.Location.HasArt = false;
            }

            region.Locations.Add(removed.Location);
            foreach (var child in region.Locations.Where(l => removed.MovedIds.Contains(l.Id) && l.ParentId == removed.Location.ParentId))
            {
                child.ParentId = removed.Location.Id;
            }

            region.UpdatedAt = DateTime.UtcNow;
            return Task.FromResult(true);
        });
    }

    public async Task<bool> DeleteAsync(string regionId, CampaignAccess access)
    {
        if (await RavenCampaignAccess.NowAsync(dbService.Store, access) is not { } current) return false;
        access = current;

        if (!access.IsDm)
        {
            return false;
        }

        using var session = dbService.Store.OpenAsyncSession();
        var region = await session.LoadAsync<RegionDocument>(regionId);
        if (region == null || region.CampaignId != access.CampaignId)
        {
            return false;
        }

        // The art of the region's places is stored on the region document and goes with it; its maps are their own documents.
        await RavenMapRepository.DeleteForRegionAsync(session, regionId);
        session.Delete(region);
        await session.SaveChangesAsync();
        dbService.RaisePlacesChanged(access.CampaignId);
        return true;
    }

    public async Task DeleteAllForCampaignAsync(string campaignId)
    {
        using var session = dbService.Store.OpenAsyncSession();
        var toDelete = await session.Query<RegionDocument, RegionsByCampaignIndex>()
            .Customize(x => x.WaitForNonStaleResults())
            .Where(r => r.CampaignId == campaignId)
            .ToListAsync();

        foreach (var doc in toDelete)
        {
            session.Delete(doc.Id);
        }

        // A campaign's maps belong to its regions, so they go with them (B13 cascade).
        await RavenMapRepository.DeleteForCampaignAsync(session, campaignId);
        await session.SaveChangesAsync();
    }
}
