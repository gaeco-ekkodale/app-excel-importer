// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { TourPanel } from './Tour'

export const TOUR_KEY = 'excelimport'
export const TOUR_MODULE_NAME = 'Excel Importer'

/**
 * Describes this module and its place in gaeco - nothing beyond it. No pointers to other
 * modules or to tools outside the platform.
 *
 * Kept as data, not JSX, so the wording can be revised without touching a component.
 */
export const TOUR_PANELS: TourPanel[] = [
	{
		title: 'Rows become instances',
		body: 'Here you turn spreadsheets into data of a use case. Every row of an Excel file becomes instances of the classes a mapping names, and the mapping says which column is which property. Relations between the instances of a row follow from the ontology.',
	},
	{
		title: 'Drop them all at once',
		body: 'Drop the spreadsheets (.xlsx) and their mappings (.mapping) together, on the field at the top right or with Upload spreadsheet. They become one batch with a line per file. Each spreadsheet is read with the mapping named like it, or with the only one dropped; an update keeps its mapping of last time.',
	},
	{
		title: 'Each line is checked first',
		body: 'Every spreadsheet is checked as soon as it is dropped: Ready, Ready with a note, or Left out with the reason. A file named like a spreadsheet already here updates it; Change says otherwise. Choose a line to see what it would add, update and withdraw, and which columns each class finds.',
	},
	{
		title: 'One button imports the batch',
		body: 'Import N spreadsheets imports those that are ready, one after the other: each once the one before is sent. When the button waits, it says why next to it. What updates withdraw from the use case you confirm once. The same card shows the progress per file, then sums up; whether the event router applied a batch it shows itself; from there the use case opens in the Instance Viewer, and Done closes it.',
	},
	{
		title: 'A spreadsheet keeps its identity',
		body: 'The list shows the spreadsheets of the use case. Choose one to update it with a new file or to remove it. Removing withdraws what it brought in, and the dialog says what that is first; the event router archives what no other source brings in. Where a value of it met one set elsewhere, the event router keeps the value in effect and shows the conflict.',
	},
]
