#!/usr/bin/env python3
"""Run every `dotnet ef` command written in the given Markdown files, exactly as written (B16).

Usage: check-doc-ef-commands.py --tracked
       check-doc-ef-commands.py <doc.md> [<doc.md> ...]

With --tracked (what CI uses) the documents are every tracked *.md file (`git ls-files`), except:
  * documents that carry the historical banner ("Historical — kept for reference.") or the "Optional, not done."
    banner near the top: they describe the past and are not meant to be copied;
  * the paths in EXCLUDED below, each with its reason.
The script prints which files it checks and which it leaves out, and why.

Keeps the documentation and CI from drifting apart: a command copied from the README or CONTRIBUTING must work.

- Finds commands in fenced code blocks (PowerShell backtick and bash backslash line continuations are joined,
  `#` comments dropped) and in inline code spans. A command is any text that starts with `dotnet ef `, plus
  `dotnet build EMS.API` or `EMS.Domain` (documented as the step before a `--no-build` command).
- Runs each one as written, from the repository root (the convention for every documented command), in the order
  written. "As written" means:
  continuation lines are joined, the text is split like a POSIX shell would (`shlex`) and run directly on the Linux
  runner, without a shell; nothing runs in PowerShell or on Windows. Identical commands run once.
- Static rules, checked before anything runs (each failure is an annotation):
  * every `dotnet ef` command is complete: it names `--project` and holds no `<placeholder>`;
  * a command whose `--project` is EMS.Domain or Pukar.Usermanagement.Domain passes `--context`
    (`AppDbContext` or `UserManagementDbContext`);
  * a `--no-build` command comes after a `dotnet build EMS.API` command in the same document.
- `migrations add` writes migration files; they are removed again (git restore and clean of the two migration
  folders) after each command, so the next command and the rest of the job see the committed tree.
- The connection strings come from the environment, as they would from a developer's user secrets
  (`ConnectionStrings__DefaultConnection`, `ConnectionStrings__UserManagementDb`), so `database update` runs
  against a real, throwaway database.

Prints one ::notice per command that worked and one ::error per command that failed (with the end of its output).
Exits 1 when any rule or command failed. Uses only the Python 3 standard library.
"""

import os
import re
import shlex
import subprocess
import sys

TAIL_LINES = 25
BANNERS = ("**Historical — kept for reference.**", "**Optional, not done.**")
BANNER_LINES = 15
# Path prefixes left out of --tracked, with the reason printed in the log.
EXCLUDED = {
    "docs/dev-org/": "dated dev-org records (B16 requirements 4.3); they record the past and are not edited",
    "docs/employee-external-identity-key-operations.md": "operational runbook left unchanged by B16 (requirements 4.3); "
    "its only mention is a prose example, not a full command",
}
MIGRATION_FOLDERS = [
    "EMS.Domain/Database/Migrations",
    "Pukar.Usermanagement/Pukar.Usermanagement.Domain/Migrations",
]
CONTEXT_BY_PROJECT = {
    "EMS.Domain": "AppDbContext",
    "Pukar.Usermanagement.Domain": "UserManagementDbContext",
}


def escape_data(value: str) -> str:
    return value.replace("%", "%25").replace("\r", "%0D").replace("\n", "%0A")


def escape_property(value: str) -> str:
    return escape_data(value).replace(":", "%3A").replace(",", "%2C")


def is_command(text: str) -> bool:
    return text.startswith("dotnet ef ") or re.match(r"^dotnet build EMS\.(API|Domain)(\s|/|\.csproj|$)", text) is not None


def extract(path: str):
    """Return [(line_number, command)] in document order."""
    commands = []
    with open(path, encoding="utf-8") as handle:
        lines = handle.read().splitlines()

    in_fence = False
    pending = ""
    pending_line = 0
    for number, raw in enumerate(lines, start=1):
        stripped = raw.strip()
        if stripped.startswith("```"):
            in_fence = not in_fence
            pending = ""
            continue
        if in_fence:
            text = re.sub(r"\s+#.*$", "", stripped) if not stripped.startswith("#") else ""
            if not text and not pending:
                continue
            continuation = text.endswith("`") or text.endswith("\\")
            if continuation:
                text = text[:-1].rstrip()
            if not pending:
                pending_line = number
            pending = (pending + " " + text).strip()
            if not continuation:
                if is_command(pending):
                    commands.append((pending_line, pending))
                pending = ""
        else:
            for span in re.findall(r"`([^`]+)`", raw):
                span = span.strip()
                if is_command(span):
                    commands.append((number, span))
    return commands


def project_of(args):
    for index, arg in enumerate(args):
        if arg == "--project" and index + 1 < len(args):
            return args[index + 1]
    return None


def option_value(args, name):
    for index, arg in enumerate(args):
        if arg == name and index + 1 < len(args):
            return args[index + 1]
    return None


def static_errors(doc, commands):
    errors = []
    built_api = False
    for number, command in commands:
        where = f"{doc}:{number}"
        if command.startswith("dotnet build"):
            built_api = built_api or re.match(r"^dotnet build EMS\.API(\s|/|\.csproj|$)", command) is not None
            continue
        args = shlex.split(command)
        if re.search(r"<[^>]+>", command):
            errors.append((where, command, "holds a <placeholder>, so it cannot be copied and run as written"))
        project = project_of(args)
        if project is None:
            errors.append((where, command, "names no --project, so it is not a complete command"))
        else:
            leaf = os.path.basename(project.rstrip("/\\")).removesuffix(".csproj")
            expected = CONTEXT_BY_PROJECT.get(leaf)
            if expected and option_value(args, "--context") != expected:
                errors.append((where, command, f"--project {project} needs --context {expected}"))
        if "--no-build" in args and not built_api:
            errors.append((where, command, "uses --no-build but no `dotnet build EMS.API` comes before it"))
    return errors


def restore_migration_folders(root):
    subprocess.run(["git", "checkout", "--", *MIGRATION_FOLDERS], cwd=root, check=False,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)
    subprocess.run(["git", "clean", "-fdq", "--", *MIGRATION_FOLDERS], cwd=root, check=False,
                   stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL)


def tracked_docs(root):
    files = subprocess.run(["git", "ls-files", "*.md"], cwd=root, capture_output=True, text=True,
                           check=True).stdout.split()
    docs = []
    for path in sorted(files):
        reason = next((why for prefix, why in EXCLUDED.items() if path == prefix or path.startswith(prefix)), None)
        if reason is None:
            with open(os.path.join(root, path), encoding="utf-8") as handle:
                head = "".join(handle.readline() for _ in range(BANNER_LINES))
            if any(banner in head for banner in BANNERS):
                reason = "historical or not-in-use banner at the top"
        if reason:
            print(f"Leaving out {path}: {reason}")
        else:
            docs.append(path)
    print(f"Checking {len(docs)} tracked Markdown file(s).")
    return docs


def main(docs):
    root = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True,
                          check=True).stdout.strip()
    if docs == ["--tracked"]:
        os.chdir(root)
        docs = tracked_docs(root)
    failed = False
    plan = []
    for doc in docs:
        commands = extract(doc)
        print(f"{doc}: {len(commands)} command(s) found")
        for number, command in commands:
            print(f"  line {number}: {command}")
        for where, command, reason in static_errors(doc, commands):
            print(f"::error title={escape_property('Documented command rule: ' + where)}::{escape_data(command + chr(10) + reason)}")
            failed = True
        folder = root
        for number, command in commands:
            plan.append((doc, number, folder, command))

    seen = set()
    passed = 0
    for doc, number, folder, command in plan:
        key = (folder, command)
        if key in seen:
            print(f"Skipping {doc}:{number} (same command already run from {os.path.relpath(folder, root) or '.'})")
            continue
        seen.add(key)
        if command.startswith("dotnet ef ") and (project_of(shlex.split(command)) is None or re.search(r"<[^>]+>", command)):
            print(f"Not running {doc}:{number} (incomplete command, reported above)")
            continue
        print(f"\n=== {doc}:{number} (from {os.path.relpath(folder, root)}) ===\n$ {command}", flush=True)
        result = subprocess.run(shlex.split(command), cwd=folder, capture_output=True, text=True)
        output = (result.stdout + result.stderr).replace("\x1b", "")
        print(output, flush=True)
        if "migrations add" in command:
            restore_migration_folders(root)
        title = f"{doc}:{number}"
        if result.returncode == 0:
            passed += 1
            last = next((line for line in reversed(output.splitlines()) if line.strip()), "done")
            print(f"::notice title={escape_property('Documented command works: ' + title)}::{escape_data(command + chr(10) + last.strip())}")
        else:
            failed = True
            tail = "\n".join(output.splitlines()[-TAIL_LINES:])
            print(f"::error title={escape_property('Documented command failed: ' + title)}::{escape_data(command + chr(10) + chr(10) + tail)}")

    print(f"\n{passed} of {len(seen)} documented command(s) worked.")
    return 1 if failed else 0


if __name__ == "__main__":
    if len(sys.argv) < 2:
        print(__doc__)
        sys.exit(2)
    sys.exit(main(sys.argv[1:]))
