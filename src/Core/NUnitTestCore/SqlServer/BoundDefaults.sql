-- Run in a test database, then reverse engineer dbo.NameExperiment.
CREATE DEFAULT dbo.NameExperimentDefault AS ' ';
GO

CREATE TYPE dbo.NameExperimentName FROM varchar(50) NOT NULL;
GO

EXEC sys.sp_bindefault N'dbo.NameExperimentDefault', N'dbo.NameExperimentName';
GO

CREATE TABLE dbo.NameExperiment
(
    Id int IDENTITY PRIMARY KEY,
    MiddleName varchar(50) NOT NULL,
    TypeDefault dbo.NameExperimentName NOT NULL,
    LastName varchar(50) NOT NULL CONSTRAINT DF_NameExperiment_LastName DEFAULT ('ordinary'),
    PlainName varchar(50) NOT NULL
);
GO

EXEC sys.sp_bindefault N'dbo.NameExperimentDefault', N'dbo.NameExperiment.MiddleName';
GO

-- MiddleName and TypeDefault use bound defaults; LastName uses a normal constraint.
INSERT INTO dbo.NameExperiment (PlainName) VALUES ('provided');
SELECT * FROM dbo.NameExperiment;
GO
