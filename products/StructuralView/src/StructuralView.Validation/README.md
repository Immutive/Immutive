# Immutive.StructuralView.Validation

[日本語](README.ja.md)

Find invalid values and conflicts between fields in an immutable model.

Reference `Immutive.StructuralView.Validation` in the model project to get Core and the generator. Call `schema.Validate(model)` to check the model. Use DataAnnotations for individual values and `[StructureRule]` on `static bool` methods for related fields.

Include the public members you validate in the schema. Metadata lookup uses reflection even with generated rule calls. Keep member metadata when trimming.

Immutive.Invariants is included. Use `[GenerateInvariantFactory]` and `[Invariant]` for conditions that must hold before construction. Validation maps these rules to schema paths and translated messages. Use `[StructureRule]` for additional validation such as warnings.

Select the first nonblank entry in the neutral .resx in field, model, shared order. Translate that key in every language. ResourceManager searches parent cultures and the default resources for that key only. Call `issue.GetMessage(culture)` to display the result. For required and range checks on models with a generated factory, a missing or malformed template falls back to the same violation code as standalone construction.

[Quality report for 1.2.0](https://immutive.github.io/Immutive/reports/#Immutive.StructuralView.Validation-1.2.0)
