-- Run in a test database, then reverse engineer dbo.NameExperiment.
CREATE DEFAULT dbo.NameExperimentDefault AS ' ';
GO

CREATE DEFAULT dbo.NameExperimentNumericDefault AS 0;
GO

CREATE TYPE dbo.NameExperimentName FROM varchar(50) NOT NULL;
GO

CREATE TABLE dbo.NameExperimentBeforeBinding
(
    Id int IDENTITY PRIMARY KEY,
    Name dbo.NameExperimentName NOT NULL
);
GO

CREATE TABLE dbo.NameExperiment
(
    Id int IDENTITY PRIMARY KEY,
    MiddleName varchar(50) NOT NULL,
    TypeOverride dbo.NameExperimentName NOT NULL CONSTRAINT DF_NameExperiment_TypeOverride DEFAULT ('override'),
    Suffix int NOT NULL,
    LastName varchar(50) NOT NULL CONSTRAINT DF_NameExperiment_LastName DEFAULT ('ordinary'),
    PlainName varchar(50) NOT NULL
);
GO

EXEC sys.sp_bindefault N'dbo.NameExperimentDefault', N'dbo.NameExperimentName', 'futureonly';
GO

ALTER TABLE dbo.NameExperiment ADD TypeDefault dbo.NameExperimentName NOT NULL;
GO

EXEC sys.sp_bindefault N'dbo.NameExperimentDefault', N'dbo.NameExperiment.MiddleName';
EXEC sys.sp_bindefault N'dbo.NameExperimentNumericDefault', N'dbo.NameExperiment.Suffix';
GO

CREATE VIEW dbo.NameExperimentView AS SELECT TypeDefault FROM dbo.NameExperiment;
GO

-- MiddleName, TypeDefault and Suffix have bound defaults; Id alone is an identity.
IF EXISTS
(
    SELECT 1
    FROM (VALUES
        (N'dbo.NameExperiment', N'MiddleName', 1),
        (N'dbo.NameExperiment', N'TypeDefault', 1),
        (N'dbo.NameExperiment', N'Suffix', 1),
        (N'dbo.NameExperiment', N'TypeOverride', 0),
        (N'dbo.NameExperiment', N'LastName', 0),
        (N'dbo.NameExperiment', N'PlainName', 0),
        (N'dbo.NameExperimentBeforeBinding', N'Name', 0),
        (N'dbo.NameExperimentView', N'TypeDefault', 0)
    ) AS expected(object_name, column_name, has_bound_default)
    LEFT JOIN sys.columns AS c ON c.object_id = OBJECT_ID(expected.object_name) AND c.name = expected.column_name
    LEFT JOIN sys.default_constraints AS dc ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
    WHERE c.column_id IS NULL
        OR CASE WHEN c.default_object_id <> 0 AND dc.object_id IS NULL THEN 1 ELSE 0 END <> expected.has_bound_default
)
    THROW 50000, 'Unexpected bound default metadata', 1;
GO

INSERT INTO dbo.NameExperiment (PlainName) VALUES ('provided');
SELECT * FROM dbo.NameExperiment;
GO
