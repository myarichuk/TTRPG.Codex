using Codex.Core.AI;
using Codex.Localization;
using Codex.Persistence;
using Codex.Plugin.Abstractions;
using Codex.Runtime;

namespace Codex.Web.Services;

/// <summary>An image picked or generated for an art slot, held in memory until it is stored.</summary>
public sealed record ArtImage(byte[] Bytes, string ContentType);

/// <summary>
/// The art slot every Library entry, place and wiki page has. Homebrew and wiki pages keep their pictures on their own
/// document and a place on its region, so the art lives and deletes with its owner; art for a
/// pack entry belongs to the campaign (the pack itself is read-only). Serving goes through
/// <see cref="MediaEndpoints"/>, which applies the Library's own visibility rules.
/// </summary>
public sealed class ArtService(IMediaStore media, IHomebrewRepository homebrew, ICampaignRepository campaigns, IRegionRepository regions, AiProviderService providers, IWikiRepository wiki,
    StorageQuota? quota = null, ISystemCatalog? systems = null)
{
    public const string Accept = "image/png,image/jpeg,image/webp,image/gif,image/avif";

    /// <summary>Why an upload can't be stored, or null when it can.</summary>
    public static string? Problem(string contentType, long size) =>
        !RavenMediaStore.AllowedContentTypes.Contains(contentType) ? "Use a PNG, JPEG, WebP, GIF or AVIF image."
        : size > RavenMediaStore.MaxBytes ? "That image is over 6 MB. Resize it and try again."
        : null;

    public static string? Url(CampaignDocument campaign, LibraryItem item)
    {
        var path = $"/media/campaigns/{campaign.Id}/library/{Uri.EscapeDataString(item.Entry.Type)}/{Uri.EscapeDataString(item.Entry.Id)}/art";
        if (item.Homebrew is { } brew)
        {
            return brew.HasArt ? $"{path}?v=h{brew.ArtVersion}" : null;
        }

        return campaign.PackArt.TryGetValue(RavenMediaStore.PackArtKey(item.Entry.Type, item.Entry.Id), out var version) ? $"{path}?v=p{version}" : null;
    }

    public static string? Url(RegionDocument region, LocationDocument location) =>
        location.HasArt ? $"/media/regions/{region.Id}/locations/{Uri.EscapeDataString(location.Id)}/art?v={location.ArtVersion}" : null;

    /// <summary>The store checks the caller's role as the campaign has it now (D15). One taken away since the page loaded
    /// is refused there, and here it is a false like any other refusal.</summary>
    private static async Task<bool> FalseWhenRefused(Func<Task<bool>> store)
    {
        try
        {
            return await store();
        }
        catch (LocalizedException ex) when (ex.Key == "Campaign.AccessChanged")
        {
            return false;
        }
    }

    /// <summary>Stores art for a Library entry; false when the caller isn't the DM or the image can't be stored.
    /// For pack art, <paramref name="campaign"/>'s <see cref="CampaignDocument.PackArt"/> is refreshed so the new URL shows at once.</summary>
    public Task<bool> PutAsync(CampaignDocument campaign, CampaignAccess access, LibraryItem item, ArtImage image) => FalseWhenRefused(() => PutCoreAsync(campaign, access, item, image));

    private async Task<bool> PutCoreAsync(CampaignDocument campaign, CampaignAccess access, LibraryItem item, ArtImage image)
    {
        if (!access.IsDm || access.CampaignId != campaign.Id || Problem(image.ContentType, image.Bytes.Length) != null)
        {
            return false;
        }

        if (item.Homebrew is { } brew)
        {
            return await PutHomebrewAsync(brew, access, image);
        }

        using (var stream = new MemoryStream(image.Bytes))
        {
            await media.PutAsync(access, campaign.Id, RavenMediaStore.PackArtName(item.Entry.Type, item.Entry.Id), stream, image.ContentType);
        }

        var key = RavenMediaStore.PackArtKey(item.Entry.Type, item.Entry.Id);
        var updated = await campaigns.UpdateAsDmAsync(access, c => c.PackArt[key] = c.PackArt.GetValueOrDefault(key) + 1);
        if (updated != null)
        {
            campaign.PackArt = updated.PackArt;
        }

        return true;
    }

    public Task<bool> PutHomebrewAsync(HomebrewEntryDocument brew, CampaignAccess access, ArtImage image) => FalseWhenRefused(() => PutHomebrewCoreAsync(brew, access, image));

    private async Task<bool> PutHomebrewCoreAsync(HomebrewEntryDocument brew, CampaignAccess access, ArtImage image)
    {
        if (!access.IsDm || string.IsNullOrEmpty(brew.Id) || brew.CampaignId != access.CampaignId || Problem(image.ContentType, image.Bytes.Length) != null)
        {
            return false;
        }

        using (var stream = new MemoryStream(image.Bytes))
        {
            await media.PutAsync(access, brew.Id, RavenMediaStore.EntryArt, stream, image.ContentType);
        }

        if (!await homebrew.SetArtAsync(brew.Id, true, access))
        {
            return false;
        }

        brew.HasArt = true;
        brew.ArtVersion++;
        return true;
    }

    public Task<bool> RemoveAsync(CampaignDocument campaign, CampaignAccess access, LibraryItem item) => FalseWhenRefused(() => RemoveCoreAsync(campaign, access, item));

    private async Task<bool> RemoveCoreAsync(CampaignDocument campaign, CampaignAccess access, LibraryItem item)
    {
        if (!access.IsDm || access.CampaignId != campaign.Id)
        {
            return false;
        }

        if (item.Homebrew is { } brew)
        {
            await media.DeleteAsync(access, brew.Id, RavenMediaStore.EntryArt);
            if (!await homebrew.SetArtAsync(brew.Id, false, access)) return false;
            brew.HasArt = false;
            brew.ArtVersion++;
            return true;
        }

        await media.DeleteAsync(access, campaign.Id, RavenMediaStore.PackArtName(item.Entry.Type, item.Entry.Id));
        var key = RavenMediaStore.PackArtKey(item.Entry.Type, item.Entry.Id);
        var updated = await campaigns.UpdateAsDmAsync(access, c => c.PackArt.Remove(key));
        if (updated != null)
        {
            campaign.PackArt = updated.PackArt;
        }

        return true;
    }

    /// <summary>Stores or removes (<paramref name="image"/> null) a place's art and records it on the location.</summary>
    public Task<bool> SetLocationAsync(string regionId, LocationDocument location, CampaignAccess access, ArtImage? image) => FalseWhenRefused(() => SetLocationCoreAsync(regionId, location, access, image));

    private async Task<bool> SetLocationCoreAsync(string regionId, LocationDocument location, CampaignAccess access, ArtImage? image)
    {
        if (!access.IsDm || (image != null && Problem(image.ContentType, image.Bytes.Length) != null))
        {
            return false;
        }

        var region = await regions.GetAsync(regionId, access);
        var stored = region?.Locations.FirstOrDefault(l => l.Id == location.Id);
        if (region == null || stored == null)
        {
            return false;
        }

        if (image == null)
        {
            await media.DeleteAsync(access, regionId, RavenMediaStore.LocationArtName(location.Id));
        }
        else
        {
            using var stream = new MemoryStream(image.Bytes);
            await media.PutAsync(access, regionId, RavenMediaStore.LocationArtName(location.Id), stream, image.ContentType);
        }

        stored.HasArt = image != null;
        stored.ArtVersion++;
        if (!await regions.UpsertLocationAsync(regionId, stored, access))
        {
            return false;
        }

        location.HasArt = stored.HasArt;
        location.ArtVersion = stored.ArtVersion;
        return true;
    }

    public static string? Url(WikiPageDocument page) =>
        page.HasArt ? $"/media/wiki/{Uri.EscapeDataString(page.Id)}/art?v={page.ArtVersion}" : null;

    /// <summary>Stores <paramref name="image"/> as the page's illustration, or removes it when null; false when the caller isn't
    /// the DM, the page is gone, or the image can't be stored. <paramref name="page"/> takes the new version.</summary>
    public Task<bool> SetWikiPageAsync(WikiPageDocument page, CampaignAccess access, ArtImage? image) => FalseWhenRefused(() => SetWikiPageCoreAsync(page, access, image));

    private async Task<bool> SetWikiPageCoreAsync(WikiPageDocument page, CampaignAccess access, ArtImage? image)
    {
        if (!access.IsDm || string.IsNullOrEmpty(page.Id) || (image != null && Problem(image.ContentType, image.Bytes.Length) != null))
        {
            return false;
        }

        if (image == null)
        {
            await media.DeleteAsync(access, page.Id, RavenMediaStore.EntryArt);
        }
        else
        {
            using var stream = new MemoryStream(image.Bytes);
            await media.PutAsync(access, page.Id, RavenMediaStore.EntryArt, stream, image.ContentType);
        }

        if (!await wiki.SetArtAsync(page.Id, image != null, access))
        {
            return false;
        }

        page.HasArt = image != null;
        page.ArtVersion++;
        return true;
    }

    /// <summary>The page's own illustration, to hand to the place it becomes; null when it has none.</summary>
    public async Task<ArtImage?> WikiPageArtAsync(WikiPageDocument page)
    {
        if (!page.HasArt) return null;
        var file = await media.GetAsync(page.Id, RavenMediaStore.EntryArt);
        return file == null ? null : new ArtImage(file.Bytes, file.ContentType);
    }

    /// <summary>Draws a picture with the user's image model, for <paramref name="campaign"/>, in its game's genre. <paramref name="visual"/> is the entry's
    /// art prompt when it has one, otherwise a short description. Refused with <c>Storage.Full</c> before anything is paid for when the
    /// campaign's owner has no room left (docs/SERVER_ACCESS_AND_VAULT.md 15).</summary>
    public async Task<ArtImage> GenerateAsync(string userId, CampaignDocument campaign, string subject, string subjectKind, string? visual, ArtShape shape, CancellationToken ct = default)
    {
        if (quota != null) await quota.EnsureRoomBeforeDrawingAsync(campaign.Id);

        // The user's own style guide, when they wrote one, in place of the house style (docs/BOOK_EXPORT.md 41.23).
        var style = await providers.ImageStyleForAsync(userId);
        GeneratedImage image;
        try
        {
            image = await providers.GenerateImageAsync(userId, AiPrompts.Image(subject, subjectKind, visual, shape, style, systems?.GetDefinition(campaign.SystemId)?.Canonical.Setting?.Genres), shape, ct);
        }
        catch (ImageTooLargeException)
        {
            throw new LocalizedException("Service.Art.TooBig");
        }

        if (!RavenMediaStore.AllowedContentTypes.Contains(image.ContentType))
        {
            throw new LocalizedException("Service.Art.BadType", image.ContentType);
        }

        if (image.Bytes.Length > RavenMediaStore.MaxBytes)
        {
            throw new LocalizedException("Service.Art.TooBig");
        }

        return new ArtImage(image.Bytes, image.ContentType);
    }
}
