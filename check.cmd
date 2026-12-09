@echo off
REM IconGrid project checks - thin wrapper around tools\mcp-notes-server\src\cli.mjs
REM Usage:  check            (all checks)
REM         check arch -v    (architecture only, incl. files that pass)
REM         check loc | version | security | xaml | index
REM Exit code: 0 = pass, 1 = violation, 2 = unknown command.
node "%~dp0tools\mcp-notes-server\src\cli.mjs" %*
