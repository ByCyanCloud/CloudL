#if (database == "mysql")
#error 当前 EF Core 模板仅支持 --database postgresql|sqlserver|dm；MySQL 请使用 --orm sqlsugar。
#endif

#if (database == "sqlite")
#error 当前 EF Core 模板仅支持 --database postgresql|sqlserver|dm；SQLite 请使用 --orm sqlsugar。
#endif

#if (database == "oracle")
#error 当前 EF Core 模板仅支持 --database postgresql|sqlserver|dm；Oracle 请使用 --orm sqlsugar。
#endif
