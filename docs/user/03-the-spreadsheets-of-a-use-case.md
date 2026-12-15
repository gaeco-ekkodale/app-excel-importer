# The spreadsheets of a use case

The list shows the spreadsheets that feed the use case, newest first, each with the mapping and
worksheet it was imported with last, how many instances and relations it sent last, and when. The list
says when the last import of a spreadsheet did not reach the Event Router; the chosen spreadsheet on the
right gives the reason.

A spreadsheet keeps its identity: updating it sends the whole new file, which takes the place of what it
sent before, and removing it withdraws what it brought in. The Event Router applies each import and
each removal as a whole, or rejects it as a whole, and shows itself whether it did.

The two symbols of the chosen spreadsheet:

- **Update with a new file** (the arrows) adds the file you choose to the batch as an update of this
  spreadsheet, whatever the file is called. A mapping chosen with it is taken as well.
- **Remove** (the bin) takes the spreadsheet out of the use case. A dialog says what it withdraws first.
