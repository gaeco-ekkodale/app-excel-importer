# Using the Excel Importer

The Excel Importer brings spreadsheet data into a use case. An import takes an Excel file and a
**mapping document**. The mapping document says which column identifies a record, which classification
of the guideline the record becomes and which column fills which property. Every row can produce several
instances, for example a building and its address, and the instances of a row are related according to
the ontology. The result appears in the chosen use case, for example in the Instances plugin.

How to sign in, create use cases and grant rights: the
[gaeco user guide](https://github.com/gaeco-ekkodale/gaeco/tree/main/docs/user).

## Pages

1. [Before you start](01-before-you-start.md): what has to be in place, the layout of the page
2. [Choosing the use case](02-choosing-the-use-case.md): which use cases are offered
3. [The spreadsheets of a use case](03-the-spreadsheets-of-a-use-case.md): the list, update and remove
4. [Dropping the files](04-dropping-the-files.md): spreadsheets and mappings into one batch
5. [The batch](05-the-batch.md): new or update, the mapping of a spreadsheet, what the check shows
6. [What the mapping needs from the spreadsheet](06-what-the-mapping-needs.md): identifying column, empty cells
7. [Importing the batch](07-importing-the-batch.md): the import and its summary
8. [Conflicts](08-conflicts.md): values someone else set in the meantime
9. [Removing a spreadsheet](09-removing-a-spreadsheet.md): what a removal withdraws
