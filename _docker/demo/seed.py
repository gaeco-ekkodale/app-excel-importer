# Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
#
# This file is part of the gaeco platform system.
#
# Use of this file is governed by the terms of the license
# in LICENSE.md at the root of this repository.
# Unauthorized copying, modification, distribution, or use of this file,
# via any medium, is strictly prohibited except as expressly permitted
# under that license.

"""Demo data of the Excel Importer: imports Demo_Raumliste.xlsx with Demo_Raumliste.mapping into the demo
use case through the importer's API, as a user would in the plugin.

The room list holds a small portfolio of two buildings with their addresses, floors and spaces (IBPDI 2.0).
The importer cannot attach rows to nodes of other sources, so the list brings its own buildings.

Runs through start.bat demo (see "Demo data of an app" in
https://github.com/gaeco-ekkodale/gaeco/blob/main/docs/developer/modules/01-setting-up-an-app.md). A second run finds the spreadsheet in the use case and changes nothing; a spreadsheet whose last
batch did not reach the event router is imported again.
"""
import json
import uuid
from pathlib import Path
from urllib.error import HTTPError, URLError
from urllib.parse import urlencode
from urllib.request import Request, urlopen

import gaeco_demo as g

IMPORTER = "http://excel-importer-server"
HERE = Path(__file__).resolve().parent
EXCEL = HERE / "Demo_Raumliste.xlsx"
MAPPING = HERE / "Demo_Raumliste.mapping"
# A building of the room list: the Instance Service shows it once the event router applied the batch.
PROBE_BUILDING = "Buerohaus Rheinufer"


def importer(method, path, admin, **kwargs):
    return g.call(method, f"{IMPORTER}{path}", admin.get(), **kwargs)


def rights_of_mapping():
    """Write on every property the mapping fills, as a rights file."""
    mapping = json.loads(MAPPING.read_text(encoding="utf-8"))
    rights = [{"classificationId": m["ClassificationMap"]["TargetClassificationIdentifier"],
               "propertyId": p["TargetPropertyIdentifier"], "right": "Write"}
              for m in mapping["Mappings"] for p in m["ParameterMappings"]]
    return {"format": "gaeco.access-rights", "version": 1, "accessRights": rights}


def upload(admin, use_case):
    """POST api/import/upload as multipart/form-data with both files and the use case id: (status, answer)."""
    boundary = f"----gaeco-demo-{uuid.uuid4().hex}"
    body = b""
    for field, path in (("excelFile", EXCEL), ("mappingFile", MAPPING)):
        body += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"{field}\"; filename=\"{path.name}\"\r\n"
                 "Content-Type: application/octet-stream\r\n\r\n").encode() + path.read_bytes() + b"\r\n"
    body += (f"--{boundary}\r\nContent-Disposition: form-data; name=\"useCaseId\"\r\n\r\n{use_case}\r\n"
             f"--{boundary}--\r\n").encode()
    request = Request(f"{IMPORTER}/api/import/upload", data=body, method="POST", headers={
        "Content-Type": f"multipart/form-data; boundary={boundary}",
        "Accept": "application/json",
        "Authorization": f"Bearer {admin.get()}",
    })
    try:
        with urlopen(request, timeout=300) as response:
            return response.status, g.parse(response.read())
    except HTTPError as error:
        return error.code, g.parse(error.read())
    except (URLError, ConnectionError, TimeoutError) as error:
        raise g.Unavailable(f"{IMPORTER}: {getattr(error, 'reason', error)}") from error


def waitable(status, answer):
    """Whether a refusal of the importer goes away by itself: use case, rights, guideline or ontology not
    read yet (403, 404, 409), Kafka not answering (503)."""
    return status in (403, 404, 409, 503) and "deleted during the import" not in g.short(answer)


def existing_spreadsheet(admin, use_case):
    def attempt():
        status, answer = importer("GET", "/api/import?" + urlencode({"useCaseId": use_case}), admin)
        return answer if status == 200 else ("wait", f"GET /api/import: HTTP {status} {g.short(answer)}")

    listed = g.wait_until("the Excel Importer", attempt)
    return next((s for s in listed if s["fileName"] == EXCEL.name), None)


def import_new(admin, use_case):
    def attempt():
        status, answer = upload(admin, use_case)
        if waitable(status, answer):
            return "wait", f"HTTP {status} {g.short(answer)}"
        return status, answer

    g.log(f"  uploading {EXCEL.name} with {MAPPING.name}")
    status, answer = g.wait_until("the upload to the Excel Importer", attempt)
    if status != 200:
        raise SystemExit(f"ERROR: the Excel Importer refused the upload with HTTP {status}: {g.short(answer)}")
    return answer


def import_again(admin, spreadsheet):
    def attempt():
        status, answer = g.send_files("PUT", f"{IMPORTER}/api/import/{spreadsheet['id']}", [("excelFile", EXCEL)],
                                      admin.get())
        if waitable(status, answer):
            return "wait", f"HTTP {status} {g.short(answer)}"
        return status, answer

    g.log(f"  importing {EXCEL.name} again, its last batch is '{spreadsheet['batch']['status']}'")
    status, answer = g.wait_until("the import in the Excel Importer", attempt)
    if status != 200:
        raise SystemExit(f"ERROR: the Excel Importer refused the import with HTTP {status}: {g.short(answer)}")
    return answer


def wait_until_sent(admin, batch):
    def attempt():
        status, answer = importer("GET", f"/api/import/batches/{batch['batchId']}", admin)
        if status != 200:
            return "wait", f"HTTP {status} {g.short(answer)}"
        return answer if answer["status"] != "sending" else ("wait", "still sending")

    report = g.wait_until("the batch of the Excel Importer", attempt)
    if report["status"] != "sent":
        raise SystemExit(f"ERROR: the batch did not reach the event router ({report['status']}): "
                         f"{'; '.join(report.get('reasons') or [])}")


def main():
    g.require("KEYCLOAK_BACKEND_URL", "KEYCLOAK_REALM")
    admin = g.Admin(["core-use-case", "core-access", "core-instance", "app-excel-importer"])
    use_case = g.use_case_id(admin)
    g.log(f"Excel Importer demo data in '{g.USE_CASE}' ({use_case})")
    g.import_rights(admin, use_case, rights_of_mapping())

    spreadsheet = existing_spreadsheet(admin, use_case)
    if spreadsheet is not None and (spreadsheet.get("batch") or {}).get("status") == "sent":
        g.log(f"  {EXCEL.name} is imported already ({spreadsheet['nodeCount']} nodes, "
              f"{spreadsheet['relationCount']} relations)")
    else:
        summary = import_new(admin, use_case) if spreadsheet is None else import_again(admin, spreadsheet)
        if summary.get("unresolvedReferences"):
            g.log(f"  not imported: {'; '.join(summary['unresolvedReferences'])}")
        wait_until_sent(admin, summary["batch"])
        g.log(f"  sent: {summary['importedRowCount']} rows, {summary['nodeCount']} nodes, "
              f"{summary['relationCount']} relations")

    g.find_node(admin, use_case, PROBE_BUILDING, "Building")
    g.log(f"Demo data of the Excel Importer in '{g.USE_CASE}': {PROBE_BUILDING} is in the graph.")


if __name__ == "__main__":
    main()
