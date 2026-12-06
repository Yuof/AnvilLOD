using Mutagen.Bethesda.Plugins.Cache;
using Mutagen.Bethesda.Plugins.Records;

namespace PenguLOD.Plugins;

internal static class PartialForms
{
    internal const uint Flag = 0x4000;

    internal static bool IsPartial(IMajorRecordGetter record) => (record.MajorRecordFlagsRaw & Flag) != 0;

    internal static T Whole<T>(ILinkCache cache, T winner) where T : class, IMajorRecordGetter
        => !IsPartial(winner) ? winner : cache.ResolveAll<T>(winner.FormKey).FirstOrDefault(r => !IsPartial(r)) ?? winner;
}
