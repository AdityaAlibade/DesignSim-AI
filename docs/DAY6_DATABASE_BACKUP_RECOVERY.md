# DesignSim AI — Day 6 Database Backup & Recovery Verification

**Owner**: Pushp Tandekar (Member 4)  
**Implementation**: `backup_database(destination_path, source_path)` & `verify_database_integrity(db_path)` in [database.py](file:///c:/Users/aliba/Desktop/DesignSim-AI/backend/app/db/database.py)

---

## 1. Safe Online WAL Backup Procedure

Raw file copies (`Copy-Item`) can corrupt or miss uncommitted WAL pages (`-wal`, `-shm`). DesignSim AI uses SQLite's online C-level backup API (`src_conn.backup(dst_conn)`), producing a clean single-file consistent snapshot even during active reads/writes. Self-overwrite (`src == dst`) is explicitly blocked (`DatabaseError`).

## 2. Verified Backup & Isolated Restore Results

1. **In-Process Benchmark (`DB-07`)**: Created online backup `bak.db` (`27.52 ms`), ran `verify_database_integrity` (`ok: True`), opened fresh `DesignRepository(bak.db)`, verified `current_revision_number == 2`.
2. **Live Packaged Restart + Backup (`task-4205`)**: Stopped `uvicorn` on port `8021`, restarted against isolated `isolated_pkg.db` (`3` revisions preserved), ran `backup_database` to `isolated_bak.db`, verified `verify_database_integrity` -> `{'ok': True, 'integrity_check': ['ok'], 'foreign_key_violations': [], 'orphan_current_revision_pointers': []}`.

## 3. Manual Backup & Restore Commands (Non-Destructive)

```powershell
cd C:\Users\aliba\Desktop\DesignSim-AI\backend
.\.venv\Scripts\python.exe -c "from app.db.database import backup_database, verify_database_integrity; dst = backup_database('backups/designsim_backup.db'); print(dst, verify_database_integrity(dst))"
```
