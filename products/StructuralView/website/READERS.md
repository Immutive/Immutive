# Observe a first visit

[日本語](READERS.ja.md) · [Design and writing](README.md) · [Choose a version](operations.md)

This sheet is for the facilitator. Share **one starting URL and one prompt** with each participant. Keep the answers and instructions out of sight.

## Run a session

1. Invite a .NET developer who has never used StructuralView. Get consent to take notes. Work with sample data and keep names, screen recordings and business data private. Start in a fresh browser profile. For B, D and E, provide an SDK that can run the sample.
2. The links below open the development build. When testing a release, check that the page and feature exist in that version and send its versioned URL. Mark unavailable features as out of scope. Use different first-time readers for English and Japanese. Keep task, version, entry point and time allowance the same. Record the device and input method. Distinguish a narrow viewport from a physical phone.
3. Ask the reader to work as usual and think aloud. Note the first route they choose. For A, give them 30 seconds on the home page, then ask “What could you use this for? Which parts would you write?” before giving them the prompt. Start the other tasks on the linked pages.
4. Ask for a prediction before the action. Afterwards, ask “Which lines and which parts of the screen led you to that conclusion?” Note where they paused, what they expected and their explanation before offering a hint. Distinguish instructions they found on the site from help you gave them.

## Give each reader one task

| ID | Start | Prompt |
|---|---|---|
| A | [Home](https://immutive.github.io/StructuralView/next/) | Show a case where only point A moves. What would a developer checking the X coordinate of B learn? What would someone checking the full list learn? |
| B | [Inside the comparison chapter](https://immutive.github.io/StructuralView/next/comparison/#compare) | Reproduce this comparison on your machine. Where are the two inputs created? What would you need to get the same result in your project? |
| C | [Shared proposal](https://immutive.github.io/StructuralView/next/playground/?compact=1) | A colleague requested a longer payment timeout. What differs from production? Check again with the timeout back at 1,000 ms. Can you send the original comparison result to someone allowed to see only the timeout? |
| D | [Editing guide](https://immutive.github.io/StructuralView/next/editing/) | In a list with two fives, change just the second value to six. Undo and redo the change. What happens to the original and the working list at each step? |
| E | [Editing guide](https://immutive.github.io/StructuralView/next/editing/) | The front and back layers both have a point named A. Change X to 25 on the back layer only. Show how to identify the intended point if the layers change order. |
| G | [Proposal to revise](https://immutive.github.io/StructuralView/next/playground/?tab=edit) | Try saving a maximum of zero payment attempts, then change it to two. How would you handle a save that the storage service rejects once? Compare the result with production. |

Run D and E on builds whose download includes `website/sample/Lists.cs`. Keep code comprehension separate from [device checks](https://github.com/Immutive/StructuralView/issues/191) for each UI.

To investigate whether readers can find the right page, give the same prompt to another first-time visitor starting from the home page. Record this attempt separately from sessions that started on the relevant page.

## Facilitator checks

- **A** The annotated types determine the tree. Inputs supply the values. The X coordinate selected with `ByKey("B")` stays at 20, so there are zero changes in scope. Across the list, A has one change from 10 to 15. Can they distinguish an ID from a position?
- **B** Both `before` and `after` are instances of `Data`. `Compare` returns a `StructureComparison`. Can they use [Install and run](content/guide.md) to identify Core, its version and generator, find the full `Program.cs` and run `dotnet run --project website/quickstart`? A changes from 10 to 15 and B from 20 to 25. How did they distinguish the development sources from a published NuGet package?
- **C** The timeout changes from 1,000 to 2,000 ms. A second change from two attempts to three is hidden. With the initial display settings, restoring the timeout leaves zero visible changes and one change in the comparison. Can they explain how limiting the comparison differs from hiding a result afterwards? The original still contains the value. The app must check permissions and restrict what it sends.
- **D** Can the reader explain why the [value list](content/editing.md#values) uses `ByIndex(1)`? The draft moves through `[5, 6]` → `[5, 5]` → `[5, 6]`. The original remains `[5, 5]`.
- **E** The [parent and child keys](content/editing.md#nested) identify A on the back layer. Only its X changes from 20 to 25. The front layer retains 10. Can the reader distinguish the parent’s position from its ID?
- **G** Zero fails validation before the save function runs. After a rejected save the accepted value is three and the draft still holds two. A retry saves two in revision B. Only the timeout differs from production r42. The app saves in memory. The page suggests steps, so record execution separately from the reader’s explanation of validation, save code and why deployment is a separate action.

## Record one session

Use [#168](https://github.com/Immutive/StructuralView/issues/168) for observations. Link the C and G results from [#239 R5](https://github.com/Immutive/StructuralView/issues/239). Keep human sessions, AI walkthroughs and automated browser tests separate. Leave anything unobserved open.

```text
Task ID, date, language, starting URL, product version, build SHA
Device, width, OS, browser, input method, SDK, package version
READ1  First action, confusing term or location, prediction vs result, elapsed time
READ2  Unaided outcome and explanation, supporting code, route to runnable sample
Hint and when given, outcome and explanation after help, setup problems, unknowns
READ3  Other language’s record, differences in display or save decisions
R5     Code to write, unseen changes, saved vs live, application responsibilities
Improvements, reasons to defer, conditions for another session
```
