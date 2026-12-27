# 0009 · Llaves de Data Protection en la base cuando no hay Storage

- **Estado:** Propuesto
- **Fecha:** 2026-12-27

## Contexto

Las cookies, los tokens de Identity y `TokenProtegido` dependen de las llaves de Data Protection, que el sitio y `tools/Tiie.Migracion` deben compartir. El diseño original las guarda en un contenedor de Storage y las cifra con una llave de Key Vault.

El acceso a Storage con Microsoft Entra exige asignar un rol, y eso solo lo puede hacer un *Owner* o un administrador de acceso. En la suscripción donde vive el sitio `tiiev2`, el equipo solo tiene *Contributor*. Key Vault sí admite directivas de acceso, que un *Contributor* puede configurar.

## Decisión

- `DataProtection:KeyUri` es obligatorio fuera de desarrollo: las llaves compartidas siempre se cifran con Key Vault.
- `DataProtection:BlobUri` es opcional. Con él, las llaves se guardan en Storage, como hasta ahora. Sin él, se guardan en la tabla `LlaveDataProtection` de la base del sitio.
- El sitio y la herramienta de migración usan la misma configuración.

## Consecuencias

- El sitio se puede desplegar sin Storage y sin que un *Owner* asigne roles, con una directiva de acceso en Key Vault que permita *Get*, *Wrap Key* y *Unwrap Key*.
- Quien obtenga una copia de la base no puede leer las llaves sin acceso a Key Vault.
- Con directivas de acceso, cualquier *Contributor* del grupo de recursos puede darse permiso sobre la llave. Con RBAC no. Donde haya un *Owner* disponible, se prefiere RBAC, como en `infra/`.
- Borrar filas de `LlaveDataProtection` invalida sesiones y enlaces ya enviados. La retención no toca esta tabla.
- Quitar o agregar `BlobUri` en un sitio en uso cambia de almacén y equivale a perder las llaves: primero hay que copiarlas.
- La migración solo agrega una tabla vacía, así que es compatible con la versión anterior del código.
- Se agrega `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`, el paquete oficial, en la misma versión que el resto de ASP.NET Core.

## Alternativas consideradas

- **Storage con un token SAS o con la clave de la cuenta:** no necesita roles, pero agrega un secreto que hay que guardar y rotar; al vencer, el sitio dejaría de leer sus llaves.
- **Llaves en el disco de App Service:** no las ve la herramienta de migración, así que los enlaces de las citas migradas no se podrían armar.
- **Llaves en la base sin cifrar:** evita Key Vault, pero una copia de la base bastaría para obtener los enlaces de todos los ciudadanos.
