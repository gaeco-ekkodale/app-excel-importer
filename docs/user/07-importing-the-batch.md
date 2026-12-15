# Importing the batch

The button at the bottom of the card says what it does, e.g. **Import 3 spreadsheets**; while it waits,
the reason is next to it. When updates would withdraw instances, a confirmation next to the button names
them and the button waits for it. **Cancel** drops the batch.

The spreadsheets are imported top to bottom, one after the other, so the Event Router gets them in the
order of the lines. Each line shows **Waiting**, **Importing** (how much is sent), **Sent** or
**Failed**. A failed spreadsheet does not stop the others. Once through, the card sums up what each did;
**Try again** imports a failed spreadsheet once more, **Open in the Instance Viewer** opens the use case.

The importer gets no answer from the Event Router: whether a batch was applied, and why one was
rejected, is shown in the Event Router plugin. When the module is busy otherwise (an import started
elsewhere, reading changed guidelines, ontologies or use cases) a card above the list shows how far it
got.
