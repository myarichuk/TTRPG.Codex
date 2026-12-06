using Codex.Runtime;
using Raven.Client.Documents.Indexes;

namespace Codex.Persistence;

public class CharacterRequestsByCampaignIndex : AbstractIndexCreationTask<CharacterRequestDocument>
{
    public CharacterRequestsByCampaignIndex()
    {
        Map = requests => from request in requests
                          select new
                          {
                              request.CampaignId,
                              request.UserId,
                              request.VaultActorId,
                              request.CreatedAt
                          };
    }
}
