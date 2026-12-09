namespace Emberglass.CustomPrefabs;

// One request per opt-in session. A positive stock return only starts the readback phase.
internal sealed class BuffRemovalGate
{
    internal enum Step { Waiting, Requested, Cleared, SaveRequested, Serializing, Refused }
    internal Step State { get; private set; }

    internal static bool IsOfflineOwner<T>(ulong platform, string name, bool connected,
        T user, T characterOwner, T character, T userCharacter) =>
        platform == 76561198004949073 && name == "Mitch" && !connected &&
        EqualityComparer<T>.Default.Equals(user, characterOwner) &&
        EqualityComparer<T>.Default.Equals(character, userCharacter);

    internal static bool MatchesReadWitness(ulong expectedWorld, ulong actualWorld, bool found,
        (int Index, int Version) expected, (int Index, int Version) actual) =>
        found && expectedWorld == actualWorld && expected == actual;

    internal const int Generated = -1142903639;

    internal struct MatchingRows<T>
    {
        internal int Count { get; private set; }
        internal T Instance { get; private set; }

        internal void Visit(int prefab, T entity)
        {
            if (prefab != Generated) return;
            Count++;
            Instance = entity;
        }
    }

    internal void Observe(bool sameOwner, int matchingRows, bool lookupFound, bool exactInstance,
        bool witnessedEntityExists, Func<bool> request)
    {
        if (State != Step.Waiting && State != Step.Requested) return;
        if (!sameOwner || matchingRows > 1) throw Refuse("ambiguous buff or owner changed");
        if (State == Step.Waiting)
        {
            if (matchingRows != 1 || !lookupFound || !exactInstance || !witnessedEntityExists)
                throw Refuse("saved buff identity not verified");
            State = Step.Requested;
            if (!request()) throw Refuse("stock removal request failed");
            return;
        }
        if ((lookupFound || matchingRows != 0) && !exactInstance)
            throw Refuse("buff identity changed during removal");
        if (matchingRows == 0 && !lookupFound && !witnessedEntityExists)
            State = Step.Cleared;
    }

    internal void AdmitSave(bool autosave, bool serialization)
    {
        if (!autosave || State != (serialization ? Step.SaveRequested : Step.Cleared))
            throw Refuse("early, unexpected or repeated save");
        State = serialization ? Step.Serializing : Step.SaveRequested;
    }

    internal InvalidOperationException Refuse(string reason)
    {
        State = Step.Refused;
        return new InvalidOperationException(reason);
    }
}
