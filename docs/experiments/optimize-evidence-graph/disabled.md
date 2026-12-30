```mermaid
graph LR
    n0["Bill.Price"]
    n1["Bill.Rows"]
    n2["Bill.WithPrice(decimal)"]
    n3["Immutive.Immutability.ImmutableAttribute"]
    n4["Immutive.Invariants.GenerateInvariantFactoryAttribute"]
    n5["Immutive.Purity.PureAttribute"]
    n6["Immutive.StructuralView.Editing.EditField＜int＞.Set"]
    n7["Immutive.StructuralView.GenerateStructureEditsAttribute"]
    n8["Immutive.StructuralView.GenerateStructureSchemaAttribute"]
    n9["Immutive.ValueCollections.ValueList＜Reading＞.SetItem"]
    n10["Immutive.ValueCollections.ValueList＜Reading＞.Sum"]
    n11["Input.Initial"]
    n12["Input.Try(int, out int)"]
    n13["MeterDraft"]
    n14["MeterDraft.Units"]
    n15["MeterDraftStructure.extension(MeterDraft).StructureSchema"]
    n16["MeterDraftStructureEditing.BeginEdit"]
    n17["MeterDraftStructureEditing.BeginEdit(Immutive.StructuralView.StructureSchema＜MeterDraft＞, MeterDraft, bool)"]
    n18["MeterDraftStructureEditing.Fields0.Units"]
    n19["MeterValue"]
    n20["MeterValue.TryCreate(int, out MeterValue？, out System.Collections.Generic.IReadOnlyList＜Immutive.Invariants.Violation＞)"]
    n21["MeterValue.Units"]
    n22["Program.Amount(long, decimal)"]
    n23["Program.Expected()"]
    n24["Program.Index(int)"]
    n25["Program.Main()"]
    n26["Program.Requested(int)"]
    n27["Program.Run(decimal［］, int, bool)"]
    n28["Program.Size"]
    n29["Program.Start()"]
    n30["Program.Steps"]
    n31["Program.Total(Immutive.ValueCollections.ValueList＜Reading＞)"]
    n32["Reading"]
    n33["Reading.Units"]
    n34["System.Collections.Generic.IEnumerable＜int＞.ToArray"]
    n35["System.ComponentModel.DataAnnotations.RangeAttribute(0,9999)"]
    n36["System.Linq.Enumerable.Repeat"]
    n37["int［］.Sum"]
    n12 -->|edit| n6
    n12 -->|read| n11
    n12 -->|read| n14
    n12 -->|read| n15
    n12 -->|edit| n16
    n12 -->|call| n17
    n12 -->|read| n18
    n12 -->|call| n20
    n12 -->|read| n21
    n13 -->|attribute| n7
    n13 -->|attribute| n8
    n19 -->|attribute| n4
    n21 -->|attribute| n35
    n22 -->|attribute| n5
    n23 -->|call| n24
    n23 -->|call| n26
    n23 -->|read| n28
    n23 -->|read| n30
    n23 -->|use| n34
    n23 -->|use| n36
    n23 -->|use| n37
    n24 -->|read| n28
    n25 -->|call| n12
    n25 -->|call| n23
    n25 -->|call| n27
    n25 -->|read| n30
    n27 -->|read| n0
    n27 -->|read| n1
    n27 -->|call| n2
    n27 -->|use| n9
    n27 -->|call| n12
    n27 -->|call| n22
    n27 -->|call| n24
    n27 -->|call| n26
    n27 -->|read| n28
    n27 -->|call| n29
    n27 -->|call| n31
    n29 -->|read| n28
    n29 -->|use| n36
    n31 -->|use| n10
    n31 -->|read| n33
    n32 -->|attribute| n3
```
