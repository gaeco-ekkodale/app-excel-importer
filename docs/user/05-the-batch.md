# The batch

The dropped files form one card, **N files dropped**, with one line per file: the spreadsheets first,
then the mappings. Each line says what would happen and where it stands:

- **Checking** while the file is sent for the check and read,
- **Ready** when it can be imported,
- **Ready · note** when it can be imported but something deserves a look, e.g. a missing column,
- **Left out** when it cannot be imported; the line says why. The others go ahead.

The cross removes a line. Choose a line to see its details on the right.

## Where a spreadsheet goes

A spreadsheet with the same name as one of the use case **updates** it; any other becomes a **new
spreadsheet**. **Change** on the line says otherwise.

- An **update** sends the whole new file, matched to the instances by their ID: new rows are added,
  changed cells updated, emptied cells cleared, and what the file no longer has is withdrawn.
- A **new spreadsheet** is kept apart from those already there. A row whose ID is already in the use case
  still names that instance; nothing is withdrawn.

Use an update for a newer version of the same spreadsheet; importing it as new would leave the old
spreadsheet's instances next to the new ones.

## The mapping of a spreadsheet

Each spreadsheet is read with the mapping of the batch named like it (*Assets.xlsx* with
*Assets.mapping*), else, for an update, with the mapping kept from its last import, else with the only
mapping of the batch. If several mappings fit none, choose its mapping on the right.

## What the check shows

The check reads the file with the mapping, as the import will, and changes nothing. For the chosen
spreadsheet:

- what would change against what this spreadsheet last sent: instances **new**, **updated**,
  **unchanged** and, for an update, **withdrawn**, listed by class and ID. Relations the file no longer
  gives are withdrawn as well. **Keep them instead** sends them again as they were, so the import only
  adds and updates. The Event Router archives a withdrawn instance only once no other source brings it in.
- the **worksheet** read, to choose another when the file has several,
- the **mapping**, to choose another one of the batch or the kept one,
- per class: the ID column, how many of its columns the sheet has, how many instances it gives, marked
  **OK**, **Check** (a missing column with the closest one named, a property the guideline does not
  know, a column you may not write, rows without an ID) or **Skipped**.

A column whose property you may not write is not imported; the values the spreadsheet sent for it before
stay. Two instances of a row get at most one relation, the one the ontologies name most closely for their
classes. Where the ontologies allow it both ways (a building aggregates storeys, and storeys buildings),
the rows decide: the class of which each instance belongs to one instance of the other is the part. If
the rows do not show that, those relations are not imported and the check says so.
