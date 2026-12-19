**Title:** SQL Server scaffolding ignores bound defaults (`CREATE DEFAULT` / `sp_bindefault`); column not configured as `ValueGeneratedOnAdd`

### Bug description

When reverse engineering a SQL Server database, columns using a legacy *bound default* (a `CREATE DEFAULT` object bound to a column or alias type via `sp_bindefault`, or set via SSMS "Default Value or Binding") are scaffolded without value generation. Bound defaults are not stored in `sys.default_constraints`, so `SqlServerDatabaseModelFactory` never sees them. Inserting an entity without setting such a non-nullable property sends `NULL`/CLR default and fails, although the database would apply the default. Adding `.ValueGeneratedOnAdd()` manually fixes it.

Expected: the column is scaffolded with `.ValueGeneratedOnAdd()` (no `DefaultValueSql`, since the expression lives in the default object).

Suggested fix: extend the column query in `GetColumns`:

```sql
CAST(CASE
    WHEN ([c].[default_object_id] <> 0 AND [dc].[object_id] IS NULL)       -- bound to column, not a DEFAULT constraint
      OR ([c].[default_object_id] = 0 AND [tp].[default_object_id] <> 0)   -- bound to the alias type
    THEN 1 ELSE 0 END AS bit) AS [has_bound_default]
```

(`dc` = `sys.default_constraints` joined on `c.default_object_id`; `tp` = the column's `sys.types` row), and:

```csharp
ValueGenerated = isIdentity || hasBoundDefault
    ? ValueGenerated.OnAdd
    : isComputed ? ValueGenerated.OnAddOrUpdate : null
```

A working implementation with tests is in ErikEJ/EFCorePowerTools#3595. Originally reported in ErikEJ/EFCorePowerTools#3593.

### Your code

```sql
CREATE DEFAULT [dbo].[NameExperimentConstraint] AS ' ';
GO
CREATE TABLE [dbo].[NameExperiment](
    [pk_name_key] int IDENTITY(1,1) NOT NULL PRIMARY KEY,
    [FirstName]   varchar(50) NULL,
    [MiddleName]  char(10) NOT NULL,
    [LastName]    char(10) NOT NULL
);
GO
EXEC sp_bindefault 'dbo.NameExperimentConstraint', 'dbo.NameExperiment.MiddleName';
```

```csharp
// After: dotnet ef dbcontext scaffold "<connection>" Microsoft.EntityFrameworkCore.SqlServer
// MiddleName is scaffolded as .IsRequired().HasMaxLength(10).IsUnicode(false).IsFixedLength()
context.NameExperiment.Add(new NameExperiment { FirstName = "a", LastName = "b" });
context.SaveChanges(); // fails: MiddleName sent as NULL
```

### Stack traces

```text
Microsoft.EntityFrameworkCore.DbUpdateException: An error occurred while saving the entity changes.
 ---> Microsoft.Data.SqlClient.SqlException: Cannot insert the value NULL into column 'MiddleName', table '...dbo.NameExperiment'; column does not allow nulls. INSERT fails.
```

### Verbose output

_Not applicable._

### EF Core version

10.0.x

### Database provider

Microsoft.EntityFrameworkCore.SqlServer

### Target framework

.NET 10.0

### Operating system

Windows 11

### IDE

Visual Studio 2026
