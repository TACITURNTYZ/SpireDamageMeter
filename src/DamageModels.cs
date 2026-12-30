using Godot;

namespace SpireDamageMeter;

internal enum DamageKind
{
    Direct,
    Poison,
    Doom,
    Pet
}

internal sealed class DamageBucket
{
    public long Total { get; set; }
    public long Direct { get; set; }
    public long Poison { get; set; }
    public long Doom { get; set; }
    public long Pet { get; set; }
    public long MaxHit { get; set; }
    public long LastHit { get; set; }

    public void Add(long amount, DamageKind kind)
    {
        if (amount <= 0) return;

        Total += amount;
        LastHit = amount;
        if (amount > MaxHit) MaxHit = amount;

        switch (kind)
        {
            case DamageKind.Direct: Direct += amount; break;
            case DamageKind.Poison: Poison += amount; break;
            case DamageKind.Doom: Doom += amount; break;
            case DamageKind.Pet: Pet += amount; break;
        }
    }

    public void Reset()
    {
        Total = 0;
        Direct = 0;
        Poison = 0;
        Doom = 0;
        Pet = 0;
        MaxHit = 0;
        LastHit = 0;
    }

    public DamageBucket Clone() => new()
    {
        Total = Total,
        Direct = Direct,
        Poison = Poison,
        Doom = Doom,
        Pet = Pet,
        MaxHit = MaxHit,
        LastHit = LastHit
    };
}

internal sealed class PlayerDamageEntry
{
    public ulong NetId { get; init; }
    public int SlotIndex { get; set; } // 0-based party slot
    public string CharacterId { get; set; } = string.Empty;
    public string CharacterName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public Texture2D? Portrait { get; set; }
    public Color AccentColor { get; set; } = Colors.Gold;
    public DamageBucket Combat { get; } = new();
    public DamageBucket Run { get; } = new();
}

internal readonly record struct PlayerRowSnapshot(
    ulong NetId,
    int SlotIndex,
    string CharacterId,
    string CharacterName,
    string DisplayName,
    Texture2D? Portrait,
    Color AccentColor,
    long Value,
    long MaxValue,
    long SectionTotal,
    long Direct,
    long Poison,
    long Doom,
    long Pet,
    long MaxHit,
    long LastHit,
    bool IsActiveTurn,
    int HitVersion
);

internal sealed class MeterSnapshot
{
    public bool HasAnyData { get; init; }
    public bool IsRunActive { get; init; }
    public bool IsInCombat { get; init; }
    public bool CanManualClear { get; init; }
    public long CombatTotal { get; init; }
    public long RunTotal { get; init; }
    public IReadOnlyList<PlayerRowSnapshot> CombatRows { get; init; } = Array.Empty<PlayerRowSnapshot>();
    public IReadOnlyList<PlayerRowSnapshot> RunRows { get; init; } = Array.Empty<PlayerRowSnapshot>();
}
