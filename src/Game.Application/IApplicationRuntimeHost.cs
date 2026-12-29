using Game.Core.Model;

namespace Game.Application;

public interface IApplicationRuntimeHost
{
    ValueTask<InventoryEntry?> SelectRefinementEquipmentAsync(
        IReadOnlyList<InventoryEntry> entries,
        CancellationToken cancellationToken);

    int GetBattleSpeedMultiplier() => 1;

    void SetBattleSpeedMultiplier(int multiplier)
    {
    }
}
