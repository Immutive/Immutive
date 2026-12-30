using System.Collections.Immutable;
using System.ComponentModel;
using System.Reflection.Metadata;

namespace Immutive.StructuralView.Editing;

// The generator binds typed accessors to slots. No raw cursor escapes the runtime.
/// <summary>Binds generated member slots to one part of the draft.</summary>
[EditorBrowsable(EditorBrowsableState.Never)]
public sealed class EditScope<T>
{
    private readonly Cursor cursor;
    internal EditScope(T original, Cursor cursor) => (Original, this.cursor) = (original, cursor);
    /// <summary>Snapshot underlying this scope.</summary>
    public T Original { get; }
    /// <summary>Return placement information for the specified member slot, if exposed.</summary>
    public EditMember? Describe(int index, string id) => cursor.Describe(index, id);
    /// <summary>Describe a generated member for a visitor, skipping unrelated diagnostic targets.</summary>
    public EditMember? Describe(IEditVisitor visitor, int index, string id) =>
        visitor is EditTargets.Resolver resolver ? resolver.Match(cursor, index, id) : cursor.Describe(index, id);
    /// <summary>Whether this scope contains changes.</summary>
    public bool HasChanges => cursor.Find()?.Changed == true;
    /// <summary>Discard changes within this scope.</summary>
    public void Revert()
    {
        if (cursor.Revert()) cursor.Draft.Publish();
    }
    /// <summary>Bind a typed value to a schema slot.</summary>
    public EditField<V> Field<V>(int index, string id, V original) => new(cursor, index, id, original);
    /// <summary>Create the scope for a nested object.</summary>
    public EditScope<V> Group<V>(int index, string id, V original) => new(original, cursor.Member(index, id));
    /// <summary>Bind immutable rows with a stable integer key and allow reuse of original positions within the draft.</summary>
    /// <remarks>The key selector must be deterministic and free of side effects. Repeated lookups may skip calls to it.
    /// Pending edits and added or removed rows are always checked separately.</remarks>
    public EditRows<int,V,F> IndexedRows<V,F>(int index, string id, ImmutableArray<V> original,
        Func<V,int> key, Func<EditScope<V>,F> fields, Func<EditScope<V>,V> build, (int Index, string Id) keyMember)
    {
        ArgumentNullException.ThrowIfNull(key);
        var rows = Rows(index, id, original, key, fields, build, keyMember);
        rows.SharePositions = !MetadataUpdater.IsSupported && !original.IsDefault && original.Length is >= 16 and <= 8192;
        return rows;
    }

    /// <summary>Bind a collection and its row reconstruction functions.</summary>
    /// <remarks>A null key selector requires an unkeyed scalar list with K = int.
    /// Its row identities are local to the draft and never used for schema comparison.
    /// For a declared key, pass its row slot and schema member ID as keyMember.
    /// Without that metadata, editors omit the key from row captions.</remarks>
    public EditRows<K,V,F> Rows<K,V,F>(int index, string id, IReadOnlyList<V> original,
        Func<V,K>? key, Func<EditScope<V>,F> fields, Func<EditScope<V>,V> build,
        (int Index, string Id)? keyMember = null) where K : notnull
    {
        if (key is null) cursor.RequireValueList<K, V>(id);
        if (keyMember is { } member && (key is null || member.Index < 0 || string.IsNullOrWhiteSpace(member.Id)))
            throw new ArgumentException("Expected the declared row key slot and ID.", nameof(keyMember));
        return new(cursor.Member(index, id, true), original, key, fields, build, keyMember);
    }
}
