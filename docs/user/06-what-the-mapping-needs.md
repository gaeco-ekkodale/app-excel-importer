# What the mapping needs from the spreadsheet

- The **identifying column** of every mapping must exist. Its value identifies the record: importing the
  same value again, from any spreadsheet and into any use case, refers to the same instance.
- Rows without a value in the identifying column produce no instance for that mapping.
- Empty cells are skipped, empty rows ignored. Column headers are compared without regard to case.
