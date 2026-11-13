# ACLI Update Version Tool

`ACLI Update Version.exe` liest die Dateiversion aus `ACLI Session Manager.exe` und aktualisiert in `ACLISessionMgr.update`:

1. den Inhalt von `<version>`,
2. die Version in der GitHub-Download-URL,
3. die Version in der GitHub-Changelog-URL.

Standardmäßig müssen alle drei Dateien im selben Verzeichnis liegen. Alternativ können die Pfade übergeben werden:

```text
ACLI Update Version.exe "Pfad\ACLI Session Manager.exe" "Pfad\ACLISessionMgr.update"
```

Vor jeder Änderung wird eine Sicherung mit Zeitstempel (`*.bak`) angelegt. Wenn nicht genau alle drei erwarteten Stellen gefunden werden, bleibt die Originaldatei unverändert.
