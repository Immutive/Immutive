using System.Collections.Immutable;

namespace Immutive.StructuralView.Editing
{
    internal sealed class MissingRowException : KeyNotFoundException;

    // Nonnegative identities refer to the original index. Added rows use session-unique negative IDs.
    // An order vector is allocated only on a structural edit, never on a scalar edit.
    /// <summary>A collection in one draft. Model keys or draft-local row IDs track rows across moves.</summary>
    public sealed class EditRows<K, T, TFields> where K : notnull
    {
        private readonly Cursor cursor;
        internal (Draft, string) Source => (cursor.Draft, cursor.Address(0));
        private readonly IReadOnlyList<T> original;
        private readonly Func<T,K>? key;
        private readonly (int Index, string Id)? keyMember;
        private readonly Func<EditScope<T>, TFields> fields;
        private readonly Func<EditScope<T>, T> rebuild;
        internal EditRows(Cursor cursor, IReadOnlyList<T> original, Func<T,K>? key,
            Func<EditScope<T>, TFields> fields, Func<EditScope<T>, T> rebuild, (int Index, string Id)? keyMember)
            => (this.cursor, this.original, this.key, this.fields, this.rebuild, this.keyMember) =
                (cursor, original, key, fields, rebuild, keyMember);

        private sealed class Delta(int count) : ISequence
        {
            public ISequence Copy()
            {
                var result = new Delta(0);
                result.Deleted.UnionWith(Deleted);
                result.Order.AddRange(Order);
                foreach (var item in Added) result.Added.Add(item.Key, item.Value);
                return result;
            }
            internal readonly HashSet<int> Deleted = new();
            internal readonly List<int> Order = Enumerable.Range(0, count).ToList();
            internal IReadOnlyList<int>? Positions;
            internal Dictionary<int, int>? PositionById;
            internal void InvalidatePositions()
            {
                Positions = null;
                PositionById = null;
            }
            internal readonly Dictionary<int, T> Added = new();

            internal int RestoreIndex(int id, int current)
            {
                // Use the same rank among surviving originals as Changes().
                int rank = id;
                foreach (int removed in Deleted)
                    if (removed < id) rank--;
                if (Added.Count == 0) return rank;

                // Adjacent additions allow multiple slots at the same rank.
                // Keep the closest one to the current slot, or the original slot for a deleted row.
                int preferred = current < 0 ? id : current;
                int index = 0;
                foreach (int row in Order)
                {
                    if (row == id) continue;
                    if (rank == 0 && (row >= 0 || index >= preferred)) break;
                    if (row >= 0) rank--;
                    index++;
                }
                return index;
            }
        }

        private Delta? State => (Delta?)cursor.Find()?.Sequence;
        private Delta Mutable()
        {
            var node = cursor.Ensure();
            var delta = (Delta)(node.Sequence ??= new Delta(original.Count));
            delta.InvalidatePositions();
            return delta;
        }

        // Value lists have no model key. Reuse the same stable IDs as row
        // cursors, even across moves, failed batches and branching undo.
        internal bool Positional => key == null;
        private K Identity(int id, T item) => key == null ? (K)(object)id : key(item);

        // Removed originals retain their address until commit. A missing member never authorizes a caption.
        // 削除した元行も確定まで同じアドレスを使う。列を特定できないキーは表示しない。
        internal EditMember? KeyMember(K value) =>
            keyMember is { } member && Lookup(value) is int id
                ? cursor.Child(id).Describe(member.Index, member.Id) : null;

        // Only the caption follows a positional row's current index. Bindings and
        // permission callbacks keep using its stable identity, including after moves.
        // 添字は表示用。並べ替え後も操作対象と権限は同じ行の識別子で判断する。
        internal string Caption(K value)
        {
            if (!Positional || State is not { } state) return value.ToString()!;
            if (state.PositionById is null)
            {
                var positions = new Dictionary<int, int>(state.Order.Count);
                for (int i = 0; i < state.Order.Count; i++) positions.Add(state.Order[i], i);
                state.PositionById = positions;
            }
            return state.PositionById[(int)(object)value].ToString();
        }

        internal string Caption(RowChange<K> change) => Positional
            ? (change.After ?? change.Before)!.Value.ToString() : change.Key.ToString()!;

        // Reading every value via ByIndex must not copy the entire list per item.
        // Only a structural change invalidates the captured order.
        private sealed class OriginalPositions(int count) : IReadOnlyList<int>
        {
            public int Count => count;
            public int this[int index] => (uint)index < (uint)count ? index :
                throw new ArgumentOutOfRangeException(nameof(index));
            public IEnumerator<int> GetEnumerator() => Enumerable.Range(0, count).GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        /// <summary>Capture the current storage order before applying view-specific LINQ operations.</summary>
        public IReadOnlyList<K> Keys()
        {
            if (key == null)
            {
                IReadOnlyList<int> ids = State is { } state
                    ? state.Positions ??= Array.AsReadOnly(state.Order.ToArray())
                    : new OriginalPositions(original.Count);
                return (IReadOnlyList<K>)ids;
            }
            var result = new K[Count];
            for (var i = 0; i < result.Length; i++) result[i] = key(Read(IdAt(i)));
            return result;
        }

        // A paged editor can discover the columns from one row. Still validate every
        // identity, including duplicates that never appear on the current page.
        internal IEnumerable<(K Key, TFields Fields)> ViewRows(bool headersOnly = false)
        {
            var seen = new HashSet<K>(Count);
            for (int i = 0; i < Count; i++)
            {
                int id = IdAt(i);
                var item = Read(id);
                var value = Identity(id, item);
                ArgumentNullException.ThrowIfNull(value);
                if (!seen.Add(value)) throw new InvalidOperationException("Duplicate row key");
                if (!headersOnly || i == 0) yield return (value, BindRow(id, item));
            }
        }

        // Reuse the check, but always pass the original cursor ID, never a display index.
        private Action<int, ISequence?>? guard;
        private TFields BindRow(int id, T item) => fields(new(item, cursor.Child(id, guard ??= Check)));

        /// <summary>Visit only rows with draft values or invalid text. Structural changes are reported separately.</summary>
        public IEnumerable<(K Key, TFields Fields)> PendingRows()
        {
            var changed = cursor.Find()?.Children;
            if (changed == null || changed.Count == 0) yield break;
            IEnumerable<int> ids = State is { } state ? state.Order.Where(changed.ContainsKey) : changed.Keys.Order();
            foreach (int id in ids)
            {
                var item = Read(id);
                yield return (Identity(id, item), BindRow(id, item));
            }
        }

        // Only immutable original rows without a draft can reuse a clean result.
        // 元の行番号は移動後も一定。追加行、入力エラー、変更のある枝は毎回評価する。
        internal IEnumerable<(int Id, K Key, TFields Fields, bool Original)> ValidationRows(HashSet<int>? clean)
        {
            var node = cursor.Find();
            var order = (node?.Sequence as Delta)?.Order;
            if (clean?.Count == original.Count && order == null)
            {
                foreach (var (value, row) in PendingRows())
                    yield return (0, value, row, false);
                yield break;
            }
            for (int i = 0; i < (order?.Count ?? original.Count); i++)
            {
                int id = order?[i] ?? i;
                bool unchanged = id >= 0 && node?.Children?.ContainsKey(id) != true;
                if (unchanged && clean?.Contains(id) == true) continue;
                var item = Read(id);
                yield return (id, Identity(id, item), BindRow(id, item), unchanged);
            }
        }

        /// <summary>Describe added, removed or moved rows relative to the original sequence.</summary>
        public IReadOnlyList<RowChange<K>> Changes()
        {
            if (State is not { } state) return [];
            var changes = new List<RowChange<K>>();
            foreach (var id in state.Deleted.Order())
                changes.Add(new(Identity(id, original[id]), RowOperation.Removed, id, null));
            // Compare survivors in their relative order. An insertion alone does not move every later row.
            int survivor = 0;
            for (int i = 0; i < state.Order.Count; i++)
            {
                int id = state.Order[i];
                if (id < 0) changes.Add(new(Identity(id, Read(id)), RowOperation.Added, null, i));
                else
                {
                    while (state.Deleted.Contains(survivor)) survivor++;
                    if (id != survivor++) changes.Add(new(Identity(id, original[id]), RowOperation.Moved, id, i));
                }
            }
            return changes;
        }

        /// <summary>Row count including additions and excluding removals.</summary>
        public int Count => State?.Order.Count ?? original.Count;
        private int IdAt(int index) => State?.Order[index] ?? index;
        private T Read(int id) => id >= 0 ? original[id] : State!.Added[id];
        private void Check(int id, ISequence? sequence)
        {
            var delta = (Delta?)sequence;
            if (id < 0 ? delta?.Added.ContainsKey(id) != true :
                id >= original.Count || delta?.Deleted.Contains(id) == true)
                throw new StaleEditException("Removed row");
        }

        internal bool SharePositions;
        private bool searched;
        private Dictionary<K, int>? indexByKey;

        private int? Lookup(K value)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (key is null)
            {
                int id = (int)(object)value;
                return (id < 0 ? State?.Added.ContainsKey(id) == true : id < original.Count) ? id : null;
            }
            int? match = null;
            // Only IndexedRows enables this path, with an ImmutableArray and K = int.
            OriginalKeyIndex<T>? index = null;
            if (SharePositions && !cursor.Draft.Expired && cursor.Draft.OriginalIndex is OriginalKeyIndex<T> candidate &&
                candidate.Matches((ImmutableArray<T>)original, (Func<T,int>)(object)key))
                index = candidate;

            // Removed original keys remain reserved until commit. Never cache the draft delta.
            bool resolved = index != null && index.TryLookup((int)(object)value, out match);
            if (!resolved && searched && original.Count >= 256)
            {
                // Index immutable originals on repeated lookup. Added/deleted rows stay in the delta.
                if (indexByKey is null)
                {
                    var map = new Dictionary<K, int>(original.Count);
                    for (int i = 0; i < original.Count; i++)
                    {
                        K k = key(original[i]);
                        if (!map.TryAdd(k, i)) map[k] = -1;
                    }
                    indexByKey = map;
                }
                if (indexByKey.TryGetValue(value, out int found))
                    match = found >= 0 ? found : throw new InvalidOperationException("Duplicate row key");
            }
            else if (!resolved)
            {
                if (SharePositions && index == null && !cursor.Draft.Expired)
                    cursor.Draft.OriginalIndex = new OriginalKeyIndex<T>((ImmutableArray<T>)original,
                        (Func<T,int>)(object)key, (int)(object)value, out match);
                else
                    for (var i = 0; i < original.Count; i++) Match(i, original[i]);
                searched = true;
            }
            if (State is { } state)
                foreach (var row in state.Added) Match(row.Key, row.Value);
            return match;

            void Match(int id, T row)
            {
                if (!EqualityComparer<K>.Default.Equals(key(row), value)) return;
                if (match.HasValue) throw new InvalidOperationException("Duplicate row key");
                match = id;
            }
        }

        internal bool TryTarget(K value, out TFields row)
        {
            if (Lookup(value) is int id)
            {
                var state = State;
                if (state?.Deleted.Contains(id) != true)
                {
                    row = BindRow(id, id >= 0 ? original[id] : state!.Added[id]);
                    return true;
                }
            }
            row = default!;
            return false;
        }

        private int Require(K value)
        {
            int id = Lookup(value) ?? throw new MissingRowException();
            Check(id, State);
            return id;
        }

        /// <summary>Whether the collection or its rows contain draft changes.</summary>
        public bool HasChanges => cursor.Find()?.Changed == true;
        /// <summary>Find the active row by its key, independent of display order.</summary>
        public TFields ByKey(K value)
        {
            int id = Require(value);
            return BindRow(id, Read(id));
        }

        /// <summary>Append a row. A model key, when present, must be unused.</summary>
        public void Add(T row)
        {
            cursor.Draft.Check(true);
            if (key != null && Lookup(key(row)).HasValue) throw new InvalidOperationException("Reserved row key");
            var id = cursor.NewId();
            var state = Mutable();
            state.Added.Add(id, row);
            state.Order.Add(id);
            cursor.Draft.Publish();
        }

        /// <summary>Remove the active row with this key.</summary>
        public void Remove(K value)
        {
            cursor.Draft.Check(true);
            int id = Require(value);
            cursor.Child(id).Revert();
            var state = Mutable();
            state.Order.Remove(id);
            if (id >= 0) state.Deleted.Add(id);
            else state.Added.Remove(id);
            Normalize(state);
            cursor.Draft.Publish();
        }

        /// <summary>Move a row to the specified zero-based storage position.</summary>
        public void Move(K value, int index)
        {
            cursor.Draft.Check(true);
            int id = Require(value);
            if ((uint)index >= (uint)Count) throw new ArgumentOutOfRangeException(nameof(index));
            if (IdAt(index) == id) return;
            var state = Mutable();
            state.Order.Remove(id);
            state.Order.Insert(index, id);
            Normalize(state);
            cursor.Draft.Publish();
        }

        /// <summary>Reset a row to its original state and relative position among surviving originals, or remove a draft addition.</summary>
        public void Revert(K value)
        {
            cursor.Draft.Check(true);
            int id = Lookup(value) ?? throw new KeyNotFoundException();
            if (id < 0) { Remove(value); return; }
            bool changed = cursor.Child(id).Revert();
            if (State is { } state)
            {
                int current = state.Order.IndexOf(id);
                int target = state.RestoreIndex(id, current);
                if (current != target)
                {
                    state.InvalidatePositions();
                    if (current < 0) state.Deleted.Remove(id);
                    else state.Order.RemoveAt(current);
                    state.Order.Insert(target, id);
                    Normalize(state);
                    changed = true;
                }
            }
            if (changed) cursor.Draft.Publish();
        }

        private void Normalize(Delta state)
        {
            if (state.Added.Count != 0 || !state.Order.SequenceEqual(Enumerable.Range(0, original.Count))) return;
            cursor.Ensure().Sequence = null;
            cursor.Prune();
        }

        /// <summary>Discard all changes to this collection.</summary>
        public void RevertAll()
        {
            if (cursor.Revert()) cursor.Draft.Publish();
        }

        /// <summary>Rebuild the current sequence in storage order for the generated editor.</summary>
        [System.ComponentModel.EditorBrowsable(System.ComponentModel.EditorBrowsableState.Never)]
        public T[] Build()
        {
            var result = new T[Count];
            var seen = key == null ? null : new HashSet<K>(result.Length);
            var changed = cursor.Find()?.Children;
            for (int i = 0; i < result.Length; i++)
            {
                int id = IdAt(i);
                T item = Read(id);
                T next = changed?.ContainsKey(id) == true
                    ? rebuild(new(item, cursor.Child(id))) : item;
                if (key != null && (key(next) is not { } k || !EqualityComparer<K>.Default.Equals(k, key(item)) || !seen!.Add(k)))
                    throw new InvalidOperationException("Invalid, changed or duplicate key");
                result[i] = next;
            }
            return result;
        }
    }
}
