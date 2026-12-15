// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

// Minimal hand-written client for the endpoints this module talks to.
// The uploads are multipart/form-data, which the generated OpenAPI fetch client does not model
// well, and they report how far they got, which fetch cannot.

/**
 * A batch sent to the event router in one Kafka transaction: the whole file of a spreadsheet, or
 * its removal as an empty batch. Whether the router applied it is shown in the router.
 */
export interface BatchReport {
	batchId: string
	importSourceId: string
	useCaseId: string
	/** `delivery` for an upload or update, `withdrawal` for a removal. */
	kind: 'delivery' | 'withdrawal'
	/**
	 * `sending` while it goes out, `sent` once it is committed, `failed` when it was aborted,
	 * `unknown` when neither its commit nor its abort was confirmed: sending it again settles it.
	 */
	status: 'sending' | 'sent' | 'failed' | 'unknown'
	fileName: string
	/** Why sending it failed, or why its outcome is unknown. */
	reasons: string[]
	startedAt: string
	closedAt: string | null
}

/** The successful response of the upload endpoint. */
export interface ImportResult {
	/**
	 * The spreadsheet this import belongs to. Uploading creates one and gives it an ID; replacing
	 * the file later addresses that ID rather than the file name, so renaming the file changes
	 * nothing.
	 */
	importSourceId: string
	/** The name the file was uploaded under. */
	fileName: string
	/** Number of data rows read from the uploaded file. */
	processedRowCount: number
	/** Number of those rows that produced any nodes. Rows matching no mapping are read but not imported. */
	importedRowCount: number
	/**
	 * Distinct nodes of the file. Lower than the imported row count whenever rows repeat something -
	 * the portfolio named in every row is one portfolio, not one per row.
	 */
	nodeCount: number
	/** Distinct relations of the file between those nodes. */
	relationCount: number
	/** Instances the spreadsheet sent before and the batch no longer has; the router withdraws them. */
	withdrawnNodeCount: number
	/** The instances and relations sent to the event router. */
	publishedEventCount: number
	/** Relations the spreadsheet sent before and the batch no longer has; withdrawn. */
	removedRelationCount: number
	/** Instances and relations the spreadsheet sent before as they are. */
	unchangedNodeCount: number
	unchangedRelationCount: number
	/** Instances new to the spreadsheet, and instances with changed or emptied cells. */
	addedNodeCount: number
	updatedNodeCount: number
	/** Relations new to the spreadsheet. */
	addedRelationCount: number
	/** The batch sent to the event router. */
	batch: BatchReport | null
	/**
	 * Mapping references the server could not resolve against the guidelines it has consumed.
	 * The import still succeeded - these columns are simply missing from it.
	 */
	unresolvedReferences: string[]
}

/** What one mapping finds in the file. */
export interface CheckedMapping {
	sourceClassification: string
	/** The classification its rows become, as an IRI. */
	classificationIdentifier: string
	identifierColumn: string
	/** The columns whose property resolved, and how many of them the file has. */
	columnCount: number
	columnsFound: number
	/** The distinct instances it gives. */
	instanceCount: number
	/** Rows without a value in the identifying column, which give no instance of it. */
	rowsWithoutIdentifier: number
}

/** A part of the mapping that cannot be used. */
export interface CheckIssue {
	/**
	 * ClassificationNotFound, NoPropertyResolved, NoIdentifierColumn and IdentifierColumnMissing
	 * leave the whole mapping out; PropertyNotFound, PropertyNotAssigned and ColumnMissing one column;
	 * RelationDirectionUnclear the relations between two classes.
	 */
	kind: string
	sourceClassification: string
	column: string | null
	/** For a column the file does not have, the column most like it. */
	closestColumn: string | null
	message: string
}

/** What an import of the files would do, worked out without changing anything. */
export interface ImportCheck {
	processedRowCount: number
	importedRowCount: number
	mappings: CheckedMapping[]
	issues: CheckIssue[]
	/** Against what the spreadsheet last sent; everything for a new one. */
	addedCount: number
	updatedCount: number
	/** Withdrawn on import, unless kept. */
	removedCount: number
	relationCount: number
	/** The first of the removed instances, by class and the value of their ID column. */
	removed: { classificationIdentifier: string; sourceId: string }[]
	relationsAddedCount: number
	/** Relations brought in before that the file no longer gives; withdrawn unless kept. */
	relationsRemovedCount: number
	/** The worksheets of the file, and the one read. */
	sheets: string[]
	sheet: string
	/** The mapping applied: the one uploaded, or the one kept from the last import. */
	mappingFileName: string
	/** Instances already in the use case that the file gives again with the same values; not in updatedCount. */
	unchangedCount: number
}

/**
 * What removing a spreadsheet would withdraw, worked out without withdrawing anything. The event
 * router archives an instance only once no other source brings it in.
 */
export interface RemovalCheck {
	removedCount: number
	removedByClassification: { classificationIdentifier: string; count: number }[]
	relationsRemovedCount: number
}

/** One spreadsheet the importer knows, as the list shows it. */
export interface ImportSource {
	/** Its identity. Stable across replacements, which is what makes it addressable. */
	id: string
	/** The use case its rows are imported into. */
	useCaseId: string
	/** The name of the file last uploaded for it. May change when the file is replaced. */
	fileName: string
	/** The mapping document last used. */
	mappingFileName: string
	/** When it was first uploaded. */
	createdAt: string
	/** When its file was last replaced. */
	updatedAt: string
	/** Whether its mapping is kept, so that an update needs only the new file. */
	hasMapping?: boolean
	/** The worksheet read last. */
	sheetName?: string | null
	/** The instances and relations it last sent. */
	nodeCount?: number
	relationCount?: number
	/** Its latest batch. */
	batch?: BatchReport | null
}

/** What removing a spreadsheet sent; it is removed. */
export interface WithdrawalResult {
	importSourceId: string
	fileName: string
	withdrawnNodeCount: number
	/** The empty batch withdrawing it. None when nothing of it had reached the event router. */
	batch: BatchReport | null
}

/** One use case the importer has consumed from the UseCaseService. */
export interface UseCase {
	id: string
	name: string
	description: string
}

/** A rejected upload, carrying whatever detail the server returned. */
export class ImportError extends Error {
	readonly status: number
	readonly unresolvedReferences: string[]

	constructor(status: number, message: string, unresolvedReferences: string[] = []) {
		super(message)
		this.name = 'ImportError'
		this.status = status
		this.unresolvedReferences = unresolvedReferences
	}
}

/** Bytes of the request body sent so far, of all of them. */
export type UploadProgress = (sent: number, total: number) => void

/** How an upload reports its progress and is stopped. */
export interface UploadOptions {
	onUploadProgress?: UploadProgress
	signal?: AbortSignal
}

export interface UploadExcelRequest extends UploadOptions {
	excelFile: File
	mappingFile: File
	useCaseId: string
	/** The worksheet to read; the first when none. */
	sheet?: string
	/** Access token of the signed-in user, forwarded as a bearer token. */
	token?: string
}

/**
 * Uploads an Excel file together with the mapping document that assigns its column headers to
 * properties of guideline classifications. The server resolves the mapping against the guidelines
 * and ontologies it consumed from Kafka, gives every row a platform-wide node identity, and sends
 * the whole file to the event router as one batch.
 */
export async function uploadExcel({
	excelFile,
	mappingFile,
	useCaseId,
	sheet,
	token,
	...options
}: UploadExcelRequest): Promise<ImportResult> {
	const body = new FormData()
	body.append('excelFile', excelFile)
	body.append('mappingFile', mappingFile)
	body.append('useCaseId', useCaseId)
	if (sheet) body.append('sheet', sheet)

	return readImportResult(await sendForm('POST', '/api/import/upload', body, token, options))
}

/**
 * Checks an import response against the contract and narrows it.
 *
 * A 200 that does not match is a broken server, not an empty import. Every field is checked rather
 * than defaulted: a missing count would be reported as "0 row(s) processed", which reads like the
 * file was empty and hides the real problem, and anything other than an array of strings in
 * unresolvedReferences reaches a .map() in the panel and takes the render down with it.
 */
function readImportResult(response: unknown): ImportResult {
	const payload = response as Partial<ImportResult> | null

	if (
		typeof payload?.importSourceId !== 'string' ||
		typeof payload?.fileName !== 'string' ||
		typeof payload?.processedRowCount !== 'number' ||
		typeof payload?.importedRowCount !== 'number' ||
		typeof payload?.nodeCount !== 'number' ||
		typeof payload?.relationCount !== 'number' ||
		typeof payload?.withdrawnNodeCount !== 'number' ||
		typeof payload?.publishedEventCount !== 'number' ||
		!isStringArray(payload?.unresolvedReferences)
	) {
		throw new ImportError(200, 'The server answered the upload with an unexpected response.')
	}

	return {
		importSourceId: payload.importSourceId,
		fileName: payload.fileName,
		processedRowCount: payload.processedRowCount,
		importedRowCount: payload.importedRowCount,
		nodeCount: payload.nodeCount,
		relationCount: payload.relationCount,
		withdrawnNodeCount: payload.withdrawnNodeCount,
		publishedEventCount: payload.publishedEventCount,
		unresolvedReferences: payload.unresolvedReferences,
		removedRelationCount: typeof payload.removedRelationCount === 'number' ? payload.removedRelationCount : 0,
		unchangedNodeCount: typeof payload.unchangedNodeCount === 'number' ? payload.unchangedNodeCount : 0,
		unchangedRelationCount: typeof payload.unchangedRelationCount === 'number' ? payload.unchangedRelationCount : 0,
		addedNodeCount: typeof payload.addedNodeCount === 'number' ? payload.addedNodeCount : 0,
		updatedNodeCount: typeof payload.updatedNodeCount === 'number' ? payload.updatedNodeCount : 0,
		addedRelationCount: typeof payload.addedRelationCount === 'number' ? payload.addedRelationCount : 0,
		batch: isBatchReport(payload.batch) ? payload.batch : null,
	}
}

/** Narrows a batch as the server sends it. */
function isBatchReport(value: unknown): value is BatchReport {
	const batch = value as Partial<BatchReport> | null
	return (
		typeof batch?.batchId === 'string' &&
		typeof batch.importSourceId === 'string' &&
		typeof batch.status === 'string' &&
		Array.isArray(batch.reasons)
	)
}

/**
 * Works out what importing the files would do - which columns each mapping finds, what cannot be
 * used, what would be added, updated and withdrawn - without changing anything. For an update the
 * spreadsheet is named, for a new one the use case.
 */
export async function checkImport({
	excelFile,
	mappingFile,
	useCaseId,
	importSourceId,
	sheet,
	token,
	...options
}: UploadOptions & {
	excelFile: File
	/** None for an update whose spreadsheet keeps its mapping. */
	mappingFile: File | null
	useCaseId: string
	importSourceId?: string
	sheet?: string
	token?: string
}): Promise<ImportCheck> {
	const body = new FormData()
	body.append('excelFile', excelFile)
	if (mappingFile) body.append('mappingFile', mappingFile)
	if (sheet) body.append('sheet', sheet)
	if (importSourceId) body.append('importSourceId', importSourceId)
	else body.append('useCaseId', useCaseId)

	const payload = (await sendForm('POST', '/api/import/check', body, token, options)) as Partial<ImportCheck> | null

	// The check decides what the user is shown before withdrawing anything, so an answer that is not
	// one fails rather than reading as "nothing would change".
	if (
		typeof payload?.processedRowCount !== 'number' ||
		typeof payload.removedCount !== 'number' ||
		!Array.isArray(payload.mappings) ||
		!Array.isArray(payload.issues) ||
		!Array.isArray(payload.removed)
	) {
		throw new ImportError(200, 'The server answered the check with an unexpected response.')
	}

	return payload as ImportCheck
}

/**
 * Replaces the file of a spreadsheet the importer already knows.
 *
 * Addresses it by ID rather than by name, so renaming the file changes nothing. The server
 * sends the whole new file as one batch; the event router replaces what the spreadsheet sent before
 * with it.
 */
export async function replaceSpreadsheet({
	importSourceId,
	excelFile,
	mappingFile,
	keepMissing,
	sheet,
	token,
	...options
}: ReplaceSpreadsheetRequest): Promise<ImportResult> {
	const body = new FormData()
	body.append('excelFile', excelFile)
	if (mappingFile) body.append('mappingFile', mappingFile)
	if (keepMissing) body.append('keepMissing', 'true')
	if (sheet) body.append('sheet', sheet)

	return readImportResult(
		await sendForm('PUT', `/api/import/${encodeURIComponent(importSourceId)}`, body, token, options),
	)
}

/** What removing a spreadsheet would withdraw, without withdrawing anything. */
export async function checkRemoval(importSourceId: string, token?: string): Promise<RemovalCheck> {
	const payload = (await request(`/api/import/${encodeURIComponent(importSourceId)}/removal`, {}, token)) as Partial<RemovalCheck> | null

	if (typeof payload?.removedCount !== 'number' || !Array.isArray(payload.removedByClassification)) {
		throw new ImportError(200, 'The server answered the removal check with an unexpected response.')
	}

	return payload as RemovalCheck
}

/** Withdraws everything a spreadsheet sent, as an empty batch, and removes it. */
export async function deleteSpreadsheet(
	importSourceId: string,
	token?: string,
): Promise<WithdrawalResult> {
	const payload = (await request(
		`/api/import/${encodeURIComponent(importSourceId)}`,
		{ method: 'DELETE' },
		token,
	)) as Partial<WithdrawalResult> | null

	// Checked in full like an import response, rather than filled in from the request: a removal
	// that answers with something else is a broken server, and should read as one.
	if (
		typeof payload?.importSourceId !== 'string' ||
		typeof payload?.fileName !== 'string' ||
		typeof payload?.withdrawnNodeCount !== 'number'
	) {
		throw new ImportError(200, 'The server answered the removal with an unexpected response.')
	}

	return {
		importSourceId: payload.importSourceId,
		fileName: payload.fileName,
		withdrawnNodeCount: payload.withdrawnNodeCount,
		batch: isBatchReport(payload.batch) ? payload.batch : null,
	}
}

/**
 * Lists the spreadsheets feeding one use case, most recently imported first.
 *
 * Every entry is checked. The list is what the duplicate check compares against, so an answer that
 * is not one must fail loudly - read as an empty list, it would let every upload through as new.
 */
export async function fetchImportSources(
	useCaseId: string,
	token?: string,
): Promise<ImportSource[]> {
	const payload = await request(
		`/api/import?useCaseId=${encodeURIComponent(useCaseId)}`,
		{},
		token,
	)

	if (!Array.isArray(payload) || !payload.every(isImportSource)) {
		throw new ImportError(200, 'The server answered the spreadsheet list with an unexpected response.')
	}

	return payload
}

/** Narrows one entry of the spreadsheet list. */
function isImportSource(value: unknown): value is ImportSource {
	const source = value as Partial<ImportSource> | null

	return (
		typeof source?.id === 'string' &&
		typeof source.useCaseId === 'string' &&
		typeof source.fileName === 'string' &&
		typeof source.mappingFileName === 'string' &&
		typeof source.createdAt === 'string' &&
		typeof source.updatedAt === 'string'
	)
}

export interface ReplaceSpreadsheetRequest extends UploadOptions {
	importSourceId: string
	excelFile: File
	/** None to apply the mapping kept from the spreadsheet's last import. */
	mappingFile: File | null
	/** Keeps what the spreadsheet brought in before and the new file no longer has, instead of withdrawing it. */
	keepMissing?: boolean
	/** The worksheet to read; the one read last time, else the first, when none. */
	sheet?: string
	/** Access token of the signed-in user, forwarded as a bearer token. */
	token?: string
}

/** Narrows an unknown value to the string list the panel iterates over. */
function isStringArray(value: unknown): value is string[] {
	return Array.isArray(value) && value.every((entry) => typeof entry === 'string')
}

/**
 * Loads the use cases the importer knows about, for the selection on the import form. They come
 * from the importer rather than straight from the UseCaseService, so the client talks to one
 * backend and the list survives a UseCaseService outage.
 */
export async function fetchUseCases(token?: string): Promise<UseCase[]> {
	const payload = await request('/api/usecases', {}, token)
	return Array.isArray(payload) ? (payload as UseCase[]) : []
}

/**
 * How many use cases the app is assigned to in PlatformConfig, whatever the caller's rights. Tells
 * an app without a use case from a caller without rights when {@link fetchUseCases} lists none.
 */
export async function fetchAssignedCount(token?: string): Promise<number> {
	const payload = (await request('/api/usecases/assigned', {}, token)) as { count?: unknown } | null
	return typeof payload?.count === 'number' ? payload.count : 0
}

/**
 * Owns the parts every call shares: the API base URL, the bearer header, reading the body and
 * turning a non-2xx response into an ImportError.
 */
async function request(path: string, init: RequestInit, token?: string): Promise<unknown> {
	const response = await fetch(`${import.meta.env.VITE_API_URL}${path}`, {
		...init,
		headers: token ? { ...init.headers, Authorization: `Bearer ${token}` } : init.headers,
	})

	const payload = await readPayload(response)

	if (!response.ok) {
		throw toImportError(response.status, payload)
	}

	return payload
}

/**
 * Sends a form like {@link request}, but with XMLHttpRequest, as fetch cannot tell how far an
 * upload got. Fails like it: with an ImportError for an answer that is not a success, with a
 * TypeError when the server is not reached, and with an AbortError when stopped.
 */
function sendForm(
	method: 'POST' | 'PUT',
	path: string,
	body: FormData,
	token: string | undefined,
	{ onUploadProgress, signal }: UploadOptions,
): Promise<unknown> {
	return new Promise((resolve, reject) => {
		const stopped = () => new DOMException('The upload was stopped.', 'AbortError')
		if (signal?.aborted) return reject(stopped())
		const xhr = new XMLHttpRequest()
		const abort = () => xhr.abort()
		signal?.addEventListener('abort', abort)
		const done = () => signal?.removeEventListener('abort', abort)

		xhr.upload.onprogress = event => {
			if (event.lengthComputable) onUploadProgress?.(event.loaded, event.total)
		}
		xhr.onload = () => {
			done()
			const payload = parsePayload(xhr.responseText)
			if (xhr.status >= 200 && xhr.status < 300) resolve(payload)
			else reject(toImportError(xhr.status, payload))
		}
		xhr.onerror = () => {
			done()
			reject(new TypeError('The server could not be reached.'))
		}
		xhr.onabort = () => {
			done()
			reject(stopped())
		}

		xhr.open(method, `${import.meta.env.VITE_API_URL}${path}`)
		if (token) xhr.setRequestHeader('Authorization', `Bearer ${token}`)
		xhr.send(body)
	})
}

/**
 * Reads the response body without assuming it is JSON: the endpoint answers a rejected upload
 * with a bare string for the simple cases and with an object for the ones that carry
 * unresolved references.
 */
async function readPayload(response: Response): Promise<unknown> {
	return parsePayload(await response.text())
}

function parsePayload(text: string): unknown {
	if (!text) return null

	try {
		return JSON.parse(text)
	} catch {
		return text
	}
}

function toImportError(status: number, payload: unknown): ImportError {
	if (typeof payload === 'string' && payload.length > 0) {
		return new ImportError(status, payload)
	}

	if (payload && typeof payload === 'object') {
		const body = payload as { message?: string; title?: string; unresolvedReferences?: unknown }
		const message = body.message ?? body.title
		if (message) {
			// Same reasoning as on the success path: the panel maps over this list, so a value that
			// is not one is dropped rather than carried into the render.
			const references = isStringArray(body.unresolvedReferences) ? body.unresolvedReferences : []
			return new ImportError(status, message, references)
		}
	}

	return new ImportError(status, `The upload failed with status ${status}.`)
}
