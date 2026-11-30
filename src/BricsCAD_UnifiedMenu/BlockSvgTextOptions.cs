using Teigha.DatabaseServices;

namespace BricsCadUnifiedMenu;

internal sealed record BlockSvgTextOptions(bool IncludeText, IReadOnlySet<string> AttributeTags)
{
    public static BlockSvgTextOptions None { get; } = new(false, new HashSet<string>(StringComparer.OrdinalIgnoreCase));
}

internal sealed record BlockSvgTextInventory(bool HasText, IReadOnlyList<string> AttributeTags);

internal static class BlockSvgTextInspector
{
    public static BlockSvgTextInventory Inspect(Transaction tr, ObjectId id)
    {
        bool text = false;
        var tags = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new HashSet<ObjectId>();
        Scan(id);
        return new BlockSvgTextInventory(text, tags.ToArray());

        void Scan(ObjectId recordId)
        {
            if (!stack.Add(recordId)) throw new InvalidOperationException("İç içe bloklarda döngü bulundu.");
            try
            {
                var record = (BlockTableRecord)tr.GetObject(recordId, OpenMode.ForRead);
                foreach (ObjectId entityId in record)
                {
                    if (tr.GetObject(entityId, OpenMode.ForRead) is not Entity entity || !entity.Visible) continue;
                    if (entity is AttributeDefinition definition)
                    {
                        if (!definition.Invisible) tags.Add(definition.Tag);
                    }
                    else if (entity is AttributeReference attribute)
                    {
                        if (!attribute.Invisible) tags.Add(attribute.Tag);
                    }
                    else if (entity is DBText || entity is MText) text = true;
                    else if (entity is BlockReference reference)
                    {
                        foreach (ObjectId attrId in reference.AttributeCollection)
                            if (tr.GetObject(attrId, OpenMode.ForRead) is AttributeReference attr && attr.Visible && !attr.Invisible)
                                tags.Add(attr.Tag);
                        Scan(reference.BlockTableRecord);
                    }
                }
            }
            finally { stack.Remove(recordId); }
        }
    }
}
