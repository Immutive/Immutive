# Immutive.StructuralView.Validation

[日本語](README.ja.md)

Reference Immutive.StructuralView.Validation in the model project to get Core and the generator. Validate an immutable snapshot with schema.Validate(model). Use DataAnnotations for individual values and StructureRule on static bool methods for related fields. The schema must expose the public members it validates. Metadata lookup uses reflection even with generated rule calls. Keep member metadata when trimming.

Immutive.Invariants is included. Use `[GenerateInvariantFactory]` and `[Invariant]` for conditions that must hold before construction. Validation maps these rules to schema paths and translated messages. Use `[StructureRule]` for additional validation such as warnings.

Select the first nonblank entry in the neutral .resx in field, model, shared order. Translate that key in every language. ResourceManager searches parent cultures and the default resources for that key only. Call `issue.GetMessage(culture)` to display the result.
