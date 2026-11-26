CREATE TABLE IF NOT EXISTS "__EFMigrationsHistory" (
    "MigrationId" TEXT NOT NULL CONSTRAINT "PK___EFMigrationsHistory" PRIMARY KEY,
    "ProductVersion" TEXT NOT NULL
);

BEGIN TRANSACTION;
CREATE TABLE "Environments" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Environments" PRIMARY KEY AUTOINCREMENT,
    "Name" TEXT COLLATE NOCASE NOT NULL,
    "BaseUrl" TEXT NOT NULL,
    "IsDefault" INTEGER NOT NULL,
    "IsArchived" INTEGER NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    "UpdatedAt" TEXT NOT NULL
);

CREATE TABLE "TestCases" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_TestCases" PRIMARY KEY AUTOINCREMENT,
    "ExternalId" TEXT NOT NULL,
    "Name" TEXT NOT NULL,
    "Layer" TEXT NOT NULL,
    "TestCaseRefs" TEXT NULL,
    "Requirements" TEXT NULL,
    "FirstSeenAt" TEXT NOT NULL
);

CREATE TABLE "Runs" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Runs" PRIMARY KEY AUTOINCREMENT,
    "EnvironmentId" INTEGER NOT NULL,
    "EnvironmentName" TEXT NOT NULL,
    "BaseUrl" TEXT NOT NULL,
    "Status" TEXT NOT NULL,
    "Trigger" TEXT NOT NULL,
    "Runner" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "StartedAt" TEXT NULL,
    "FinishedAt" TEXT NULL,
    "Total" INTEGER NOT NULL,
    "Passed" INTEGER NOT NULL,
    "Failed" INTEGER NOT NULL,
    "ExpectedFailed" INTEGER NOT NULL,
    "Skipped" INTEGER NOT NULL,
    "NotRun" INTEGER NOT NULL,
    CONSTRAINT "FK_Runs_Environments_EnvironmentId" FOREIGN KEY ("EnvironmentId") REFERENCES "Environments" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "TestData" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_TestData" PRIMARY KEY AUTOINCREMENT,
    "RunId" INTEGER NOT NULL,
    "TestCaseId" INTEGER NULL,
    "Kind" TEXT NOT NULL,
    "ExternalId" TEXT NOT NULL,
    "ParentExternalId" TEXT NULL,
    "CreatedAt" TEXT NOT NULL,
    "CleanupStatus" TEXT NOT NULL,
    "CleanedAt" TEXT NULL,
    "CleanupNote" TEXT NULL,
    CONSTRAINT "FK_TestData_Runs_RunId" FOREIGN KEY ("RunId") REFERENCES "Runs" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_TestData_TestCases_TestCaseId" FOREIGN KEY ("TestCaseId") REFERENCES "TestCases" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "TestResults" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_TestResults" PRIMARY KEY AUTOINCREMENT,
    "RunId" INTEGER NOT NULL,
    "TestCaseId" INTEGER NOT NULL,
    "Status" TEXT NOT NULL,
    "Outcome" TEXT NULL,
    "StartedAt" TEXT NULL,
    "FinishedAt" TEXT NULL,
    "DurationMs" REAL NULL,
    "BugRef" TEXT NULL,
    "FailureMessage" TEXT NULL,
    "StackTrace" TEXT NULL,
    CONSTRAINT "FK_TestResults_Runs_RunId" FOREIGN KEY ("RunId") REFERENCES "Runs" ("Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_TestResults_TestCases_TestCaseId" FOREIGN KEY ("TestCaseId") REFERENCES "TestCases" ("Id") ON DELETE RESTRICT
);

CREATE TABLE "Evidence" (
    "Id" INTEGER NOT NULL CONSTRAINT "PK_Evidence" PRIMARY KEY AUTOINCREMENT,
    "TestResultId" INTEGER NOT NULL,
    "Kind" TEXT NOT NULL,
    "RelativePath" TEXT NOT NULL,
    "ContentType" TEXT NOT NULL,
    "SizeBytes" INTEGER NOT NULL,
    "Sha256" TEXT NOT NULL,
    "CreatedAt" TEXT NOT NULL,
    CONSTRAINT "FK_Evidence_TestResults_TestResultId" FOREIGN KEY ("TestResultId") REFERENCES "TestResults" ("Id") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_Environments_IsDefault" ON "Environments" ("IsDefault") WHERE IsDefault = 1;

CREATE UNIQUE INDEX "IX_Environments_Name" ON "Environments" ("Name") WHERE IsArchived = 0;

CREATE INDEX "IX_Evidence_TestResultId" ON "Evidence" ("TestResultId");

CREATE INDEX "IX_Runs_EnvironmentId_CreatedAt" ON "Runs" ("EnvironmentId", "CreatedAt");

CREATE UNIQUE INDEX "IX_TestCases_ExternalId" ON "TestCases" ("ExternalId");

CREATE INDEX "IX_TestData_CleanupStatus" ON "TestData" ("CleanupStatus");

CREATE INDEX "IX_TestData_RunId" ON "TestData" ("RunId");

CREATE INDEX "IX_TestData_TestCaseId" ON "TestData" ("TestCaseId");

CREATE UNIQUE INDEX "IX_TestResults_RunId_TestCaseId" ON "TestResults" ("RunId", "TestCaseId");

CREATE INDEX "IX_TestResults_TestCaseId" ON "TestResults" ("TestCaseId");

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261126083223_InitialCreate', '10.0.15');

COMMIT;

BEGIN TRANSACTION;
ALTER TABLE "Runs" ADD "StatusReason" TEXT NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261126091000_AddRunStatusReason', '10.0.15');

COMMIT;

BEGIN TRANSACTION;
ALTER TABLE "Runs" ADD "CodeVersion" TEXT NULL;

INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
VALUES ('20261126105009_AddRunCodeVersion', '10.0.15');

COMMIT;

