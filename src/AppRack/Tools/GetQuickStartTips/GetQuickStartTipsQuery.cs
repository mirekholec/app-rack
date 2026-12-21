using AppRack.Apps;
using AppRack.Data;
using Microsoft.EntityFrameworkCore;

namespace AppRack.Tools.GetQuickStartTips;

/// <summary>Reads the tips the user keeps in the Start app (wwwroot/quickstart).</summary>
public sealed class GetQuickStartTipsQuery(AppDbContext db)
{
    public async Task<QuickStartTips> ExecuteAsync(CancellationToken cancellationToken)
    {
        var item = await db.AppData.ForDocument<StoredQuickStartTips>().SingleOrDefaultAsync(cancellationToken);
        if (item is null)
        {
            return new QuickStartTips([]);
        }

        var stored = item.ReadAs<StoredQuickStartTips>();
        return new QuickStartTips([.. stored.Tips.Select(tip => new QuickStartTip(tip.Id, tip.Title, tip.Description))]);
    }
}
