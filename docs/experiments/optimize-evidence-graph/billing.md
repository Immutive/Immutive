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
    n10["Immutive.ValueCollections.ValueList＜Reading＞.SetItem via Immutive.Optimize.Generated.Edit2"]
    n11["Immutive.ValueCollections.ValueList＜Reading＞.Sum"]
    n12["Immutive.ValueCollections.ValueList＜Reading＞.Sum via Immutive.Optimize.Generated.Query1"]
    n13["Input.Initial"]
    n14["Input.Try(int, out int)"]
    n15["MeterDraft"]
    n16["MeterDraft.Units"]
    n17["MeterDraftStructure.extension(MeterDraft).StructureSchema"]
    n18["MeterDraftStructureEditing.BeginEdit"]
    n19["MeterDraftStructureEditing.BeginEdit(Immutive.StructuralView.StructureSchema＜MeterDraft＞, MeterDraft, bool)"]
    n20["MeterDraftStructureEditing.Fields0.Units"]
    n21["MeterValue"]
    n22["MeterValue.TryCreate(int, out MeterValue？, out System.Collections.Generic.IReadOnlyList＜Immutive.Invariants.Violation＞)"]
    n23["MeterValue.Units"]
    n24["Program.Amount(long, decimal)"]
    n25["Program.Expected()"]
    n26["Program.Index(int)"]
    n27["Program.Main()"]
    n28["Program.Requested(int)"]
    n29["Program.Run(decimal［］, int, bool)"]
    n30["Program.Size"]
    n31["Program.Start()"]
    n32["Program.Steps"]
    n33["Program.Total(Immutive.ValueCollections.ValueList＜Reading＞)"]
    n34["Reading"]
    n35["Reading.Units"]
    n36["System.Collections.Generic.IEnumerable＜int＞.ToArray"]
    n37["System.ComponentModel.DataAnnotations.RangeAttribute(0,9999)"]
    n38["System.Linq.Enumerable.Repeat"]
    n39["int［］.Sum"]
    n14 -->|edit| n6
    n14 -->|read| n13
    n14 -->|read| n16
    n14 -->|read| n17
    n14 -->|edit| n18
    n14 -->|call| n19
    n14 -->|read| n20
    n14 -->|call| n22
    n14 -->|read| n23
    n15 -->|attribute| n7
    n15 -->|attribute| n8
    n21 -->|attribute| n4
    n23 -->|attribute| n37
    n24 -->|attribute| n5
    n25 -->|call| n26
    n25 -->|call| n28
    n25 -->|read| n30
    n25 -->|read| n32
    n25 -->|use| n36
    n25 -->|use| n38
    n25 -->|use| n39
    n26 -->|read| n30
    n27 -->|call| n14
    n27 -->|call| n25
    n27 -->|call| n29
    n27 -->|read| n32
    n29 -->|read| n0
    n29 -->|read| n1
    n29 -->|call| n2
    n29 -->|use| n9
    n29 -->|intercept| n10
    n29 -->|call| n14
    n29 -->|call| n24
    n29 -->|call| n26
    n29 -->|call| n28
    n29 -->|read| n30
    n29 -->|call| n31
    n29 -->|call| n33
    n31 -->|read| n30
    n31 -->|use| n38
    n33 -->|use| n11
    n33 -->|intercept| n12
    n33 -->|read| n35
    n34 -->|attribute| n3
```
