-- Tablas de la base de 2016, copiadas del script generado el 26/10/2026 con nombres, tipos y nulabilidad
-- sin cambios. Se omiten los 41 procedimientos almacenados y las opciones de almacenamiento.
-- LectorOrigen.cs lee estas tablas; `analizar` verifica que existan las columnas que usa.
--
-- Las pruebas de integración crean con este script una base de origen de ejemplo.

CREATE TABLE dbo.Cita (
    CitaId int IDENTITY(1000, 1) NOT NULL PRIMARY KEY,
    Folio varchar(13) NULL,
    EntidadId tinyint NOT NULL,
    MunicipioId smallint NOT NULL,
    ModuloId int NOT NULL,
    TramiteId int NOT NULL,
    CURP varchar(18) NOT NULL,
    Nombre varchar(80) NOT NULL,
    ApellidoP varchar(80) NOT NULL,
    ApellidoM varchar(80) NULL,
    FechaNacimiento date NOT NULL,
    Sexo char(1) NOT NULL,
    Celular varchar(10) NOT NULL,
    Email varchar(150) NOT NULL,
    Estatus varchar(10) NOT NULL,
    FechaCreacion datetime NOT NULL
);

CREATE TABLE dbo.Entidad (
    EntidadId tinyint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_entidadFed PRIMARY KEY,
    Entidad varchar(150) NOT NULL,
    Estatus bit NULL CONSTRAINT DF_Entidad_Estatus DEFAULT ((1))
);

CREATE TABLE dbo.Horario (
    HorarioId int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    TramiteId int NOT NULL,
    Hora time(7) NOT NULL,
    Turnos tinyint NOT NULL,
    Estatus bit NOT NULL,
    FechaModificacion datetime NOT NULL
);

-- La fecha de la cita vive aquí, no en Cita. CitaInsertar guarda Estatus = 0 siempre: no indica nada.
CREATE TABLE dbo.HorarioCita (
    HorarioId int NOT NULL,
    CitaID int NOT NULL,
    FechaCita date NULL,
    Estatus bit NULL,
    CONSTRAINT PK_HorarioCita PRIMARY KEY (HorarioId, CitaID)
);

CREATE TABLE dbo.Modulo (
    ModuloId int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    Nombre varchar(120) NULL,
    EntidadId tinyint NULL,
    MunicipioId smallint NULL,
    HorarioAtencion varchar(255) NULL,
    Calle varchar(100) NULL,
    NumExt varchar(15) NULL,
    NumInt varchar(15) NULL,
    Colonia varchar(50) NULL,
    CodigoPostal varchar(5) NULL,
    Poblacion varchar(80) NULL,
    Telefono varchar(10) NULL,
    Email varchar(150) NULL,
    Estatus bit NULL,
    FechaModificacion datetime NULL
);

CREATE TABLE dbo.Municipio (
    MunicipioId smallint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_municipio PRIMARY KEY,
    EntidadId tinyint NOT NULL CONSTRAINT FK_municipio_entidadFed REFERENCES dbo.Entidad (EntidadId),
    Municipio varchar(250) NOT NULL,
    Estatus bit NULL
);

-- Sin uso en la aplicación de 2016; sirve para cruzar los totales históricos (docs/14).
CREATE TABLE dbo.Reporte (
    ReporteId int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    Tipo varchar(12) NOT NULL,
    ModuloId int NOT NULL,
    Fecha date NOT NULL,
    Total int NOT NULL
);

-- Sin uso en la aplicación de 2016: los requisitos se leen de Tramite.Requisitos.
CREATE TABLE dbo.Requisito (
    RequisitoId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Requisito_Id PRIMARY KEY,
    Requisitos varchar(max) NOT NULL,
    Estatus bit NOT NULL,
    FechaModificacion datetime NOT NULL
);

-- Un trámite del sistema anterior es un tipo de trámite atendido en un módulo (la «oferta» de la versión 2).
CREATE TABLE dbo.Tramite (
    TramiteId int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    ModuloId int NULL,
    Nombre varchar(80) NULL,
    Detalle varchar(255) NULL,
    Requisitos varchar(max) NULL,
    Notas varchar(max) NULL,
    Costo money NULL,
    Estatus bit NULL,
    FechaModificacion datetime NULL
);

CREATE TABLE dbo.Usuario (
    UsuarioId int IDENTITY(1, 1) NOT NULL PRIMARY KEY,
    ModuloId int NULL,
    Nombre varchar(80) NOT NULL,
    ApellidoP varchar(80) NOT NULL,
    ApellidoM varchar(80) NULL,
    Email varchar(150) NULL,
    Username varchar(25) NOT NULL,
    Contraseña varchar(255) NOT NULL,
    Tipo tinyint NOT NULL,
    Estatus bit NOT NULL,
    FechaModificacion datetime NOT NULL
);
