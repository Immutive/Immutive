using System.Threading;

namespace Immutive.ValueCollections;

// Hashes are process-local; zero is a valid computed hash. Concurrent computation
// is harmless because elements must have stable equality and hash codes.
internal struct HashCache
{
    private int value;
    private int ready;
    public bool TryGet(out int hash)
    {
        if (Volatile.Read(ref ready) == 0) { hash = 0; return false; }
        hash = value;
        return true;
    }
    public int Store(int hash)
    {
        value = hash;
        Volatile.Write(ref ready, 1);
        return hash;
    }
}
