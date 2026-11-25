using System;

namespace BetterRimworlds.PoluxKeeper;

// Pure rules for the pollution-clearing stat and its Harmony work adjustment.
// Kept free of Verse/RimWorld types so the standalone test suite can verify the
// Intellect curve, Moving capacity scaling, Detoxifier matching, and the exact
// tick-delta arithmetic directly.
public static class PollutionCleanSpeedRules
{
    public const float IntellectBase = 0.60f;
    public const float IntellectPerLevel = 0.06f;
    public const float DetoxifierMultiplier = 1.5f;
    public const float MinSpeed = 0.10f;

    public static float IntellectFactor(int clampedSkillLevel)
    {
        if (clampedSkillLevel < 0)
            clampedSkillLevel = 0;
        else if (clampedSkillLevel > 20)
            clampedSkillLevel = 20;

        return IntellectBase + IntellectPerLevel * clampedSkillLevel;
    }

    public static float DetoxifierFactor(bool hasDetoxifierBionic)
    {
        return hasDetoxifierBionic ? DetoxifierMultiplier : 1f;
    }

    // A pawn with any number of Detoxifier bionics still gets one flat bonus.
    public static float DetoxifierFactor(int matchedBionicCount)
    {
        return matchedBionicCount > 0 ? DetoxifierMultiplier : 1f;
    }

    public static float ComputeSpeed(
        float baseValue,
        int? intellectLevel,
        float movingCapacity,
        bool hasDetoxifierBionic,
        float globalWorkSpeed = 1f)
    {
        if (movingCapacity < 0f)
            movingCapacity = 0f;

        float speed = baseValue * globalWorkSpeed;
        speed *= intellectLevel.HasValue ? IntellectFactor(intellectLevel.Value) : 1f;
        speed *= movingCapacity;
        speed *= DetoxifierFactor(hasDetoxifierBionic);

        return speed < MinSpeed ? MinSpeed : speed;
    }

    public static bool MatchesDetoxifierToken(string defName, string spawnedThingDefName, string label)
    {
        return ContainsDetoxifier(defName)
            || ContainsDetoxifier(spawnedThingDefName)
            || ContainsDetoxifier(label);
    }

    // The Harmony wrapper adds this offset before running vanilla's own
    // GeneralLaborSpeed gain, so the total tick gain becomes effective * delta.
    public static float ComputeWorkDeltaAdjustment(
        float effectiveSpeed,
        float vanillaGeneralLaborSpeed,
        int delta)
    {
        return (effectiveSpeed - vanillaGeneralLaborSpeed) * delta;
    }

    private static bool ContainsDetoxifier(string value)
    {
        return !string.IsNullOrEmpty(value)
            && value.IndexOf("Detoxifier", StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
