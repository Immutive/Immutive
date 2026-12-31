## Release 1.0.0

### New Rules

Rule ID | Category | Severity | Notes
--------|----------|----------|-------
PURE001 | Purity | Warning | External state or side effect
PURE002 | Purity | Info | Explicit throw or potential exception in a calculation
PURE003 | Purity | Warning | Unverified operation or signature
PURE004 | Purity | Warning | Invalid external purity assumption
PURE005 | Purity | Info | Call relies on a consumer's purity assumption
PURE006 | Purity | Error | Conflicting Pure and Impure declarations
