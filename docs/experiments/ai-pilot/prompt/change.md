# Specification change

Change only the rules for *new* proposals.

- For Stock >= 20, reserve at least 2 further units after replacement. This includes Stock == 20. At lower stock the old rule still applies.
- Selected speeds 256 through 260 inclusive are now prohibited.
- Old committed values remain readable. Replacing a grandfathered order and editing the other cell of a grandfathered factory must still work. Never apply the new rules to previously committed or unselected values. Keep all failure and recovery behavior.

Group D should compare both changed models using the supplied optional tool before submitting. Check that its examples reflect this request. Any group may self-test locally.
