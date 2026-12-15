// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Plain helpers without React, so that `npm test` runs what uses them in Node.

import type { ImportSource } from '../../api/importApi'

/** The two files of an import: the spreadsheet and the mapping that reads it. */
export type FileKind = 'spreadsheet' | 'mapping'

export const KIND_LABEL: Record<FileKind, string> = {
	spreadsheet: 'Spreadsheet',
	mapping: 'Mapping',
}

/** The file types each kind is taken as. */
export const KIND_EXTENSIONS: Record<FileKind, string[]> = {
	spreadsheet: ['.xlsx'],
	mapping: ['.mapping', '.json'],
}

export const ACCEPTED_EXTENSIONS = [...KIND_EXTENSIONS.spreadsheet, ...KIND_EXTENSIONS.mapping]

/** The kind of a file by its extension; undefined for any other file. */
export const kindOf = (file: { name: string }): FileKind | undefined => {
	const name = file.name.toLowerCase()
	return (Object.keys(KIND_EXTENSIONS) as FileKind[]).find(kind =>
		KIND_EXTENSIONS[kind].some(extension => name.endsWith(extension)),
	)
}

/** A count with its noun, in the plural unless it is one. */
export const counted = (value: number, one: string, many = `${one}s`) =>
	`${value.toLocaleString()} ${value === 1 ? one : many}`

export const formatSize = (bytes?: number) => {
	if (bytes === undefined) return '-'
	if (bytes < 1024) return `${bytes} B`
	const units = ['KB', 'MB', 'GB']
	let value = bytes / 1024
	let unit = 0
	while (value >= 1024 && unit < units.length - 1) {
		value /= 1024
		unit++
	}
	return `${value.toLocaleString(undefined, { maximumFractionDigits: value < 10 ? 1 : 0 })} ${units[unit]}`
}

export const formatDate = (iso?: string) => {
	const date = iso ? new Date(iso) : undefined
	return date && !Number.isNaN(date.valueOf())
		? date.toLocaleString(undefined, {
				day: 'numeric',
				month: 'short',
				year: 'numeric',
				hour: '2-digit',
				minute: '2-digit',
			})
		: '-'
}

/** The name of a class from its IRI: what follows its last slash or hash. */
export const classLabel = (identifier: string) =>
	identifier.split(/[/#]/).filter(Boolean).pop() ?? identifier

/** The file name without its extension. */
export const stem = (fileName: string) => fileName.replace(/\.[^.]+$/, '')

/** What a spreadsheet brings into the use case, in one line; a dash while not counted. */
export const bringsText = (source: ImportSource) =>
	source.nodeCount === undefined
		? '-'
		: `${counted(source.nodeCount, 'instance')} · ${counted(source.relationCount ?? 0, 'relation')}`
