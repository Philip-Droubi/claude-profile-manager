Profile Manager for Claude
==========================

Todas tus cuentas de Claude en un solo equipo. Abre la cuenta que necesitas, protege tus sesiones
locales, llévalas a otro equipo y libera el espacio que Claude ocupa de más. Los cambios requieren tu
confirmación.

Aplicación no oficial, desarrollada de forma independiente de Anthropic.


Qué puedes hacer
----------------
- Perfiles: cada perfil tiene su propia instancia de Claude Desktop con su cuenta, sus chats, sus
  sesiones y su configuración. Puedes añadir perfiles, cambiarles el nombre o el color y eliminarlos.
  Cada uno tiene un acceso directo en el escritorio y en el menú Inicio («Claude <nombre>»).
- Sesiones: consulta las sesiones locales de Claude Code de todos tus perfiles, tanto las de la pestaña
  Code como las del terminal. Puedes ver cuáles eliminará Claude pronto por su política de conservación,
  abrirlas, exportarlas o hacer una copia de seguridad.
- Copias de seguridad y traslado: guarda perfiles o sesiones individuales en un archivo .cpm que puedes
  proteger con contraseña. Puedes restaurar la copia como perfil nuevo, dentro de un perfil o en
  sustitución de uno. «Trasladar a otro equipo» empaqueta tus perfiles y los desempaqueta en el equipo
  nuevo, aunque cambien el nombre de usuario o las letras de unidad.
- Limpieza: mide el espacio que ocupan las cachés, los registros, las versiones antiguas y las sesiones
  antiguas de Claude. Libera el espacio de los elementos que marques.
- Diagnóstico: comprueba la instalación de Claude, los accesos directos, las sesiones guardadas en una
  carpeta equivocada y las que Claude eliminará pronto. Si hay una solución, aparece el botón «Reparar».
  «Copiar informe» omite tu carpeta personal, tus direcciones de correo y tu nombre de usuario.


Cómo protege tus datos
----------------------
- Nunca lee tus contraseñas ni tus tokens de inicio de sesión. Los datos de inicio de sesión solo se
  incluyen en «Copia completa para este equipo», que exige una contraseña.
- Nunca elimina ni mueve las carpetas del perfil principal.
- Los perfiles y las sesiones eliminados se conservan en cuarentena durante 7 días para que puedas
  recuperarlos. También se conservan los restos de perfiles eliminados, los lanzadores antiguos, las
  carpetas de copias antiguas y las sesiones antiguas que limpies. Las cachés, los registros, los
  archivos temporales, las versiones antiguas de Claude Code, el historial antiguo de operaciones que se
  pueden deshacer y las copias automáticas antiguas se eliminan de inmediato. Cada fila de Limpieza
  indica qué pasará. Para vaciar la cuarentena definitivamente antes de tiempo, selecciona los elementos
  eliminados que se conservan para deshacer la operación e introduce cuántos hay.
- Mientras Claude esté abierto para un perfil, la aplicación no modifica sus datos. Solo puede limpiar
  archivos de registro antiguos. Cierra Claude primero con el botón «Cerrar».
- Tus chats se guardan en tu cuenta de Claude en línea. Para conservar una copia en este equipo, usa la
  exportación oficial de Claude.


Requisitos
----------
- Windows 10 u 11 con Claude Desktop instalado desde Microsoft Store o con el instalador independiente.
  Abre Claude una vez antes de añadir perfiles.
- Unos 200 MB libres para la aplicación, además de espacio para tus copias.


Primeros pasos
--------------
1. Cierra Claude.
2. Abre Profile Manager for Claude. La primera vez busca tus perfiles, ofrece importar los creados con
   los scripts antiguos y sugiere una carpeta para las copias de seguridad.
3. Añade un perfil, ábrelo con su acceso directo e inicia sesión con la cuenta que quieras usar.
4. Haz tu primera copia de seguridad en la pestaña de copias y traslado.

Puedes ejecutar la aplicación desde su carpeta o instalarla para tu usuario desde Acerca de > Instalar en
este equipo. Una vez instalada, los accesos directos siguen funcionando aunque muevas o elimines el
archivo descargado.


Dónde se guardan los archivos
-----------------------------
- Configuración, lista de perfiles, historial de actividad y cuarentena:
  %LOCALAPPDATA%\ClaudeProfileManager
- Copias de seguridad: la carpeta que elijas. Por defecto es «Claude Backups» en una unidad con espacio.
- Los archivos de cada perfil permanecen donde los guarda Claude.


Traslado a un equipo nuevo
--------------------------
1. En el equipo nuevo, instala Claude, ábrelo una vez y ciérralo.
2. Instala esta aplicación.
3. Copia el archivo de copia de seguridad (.cpm) al equipo nuevo.
4. Ábrelo con esta aplicación, en la pestaña de copias y traslado > Trasladar a otro equipo >
   Desempaquetar.
5. Inicia sesión en cada perfil con su cuenta original.
6. Lleva contigo las carpetas de tus proyectos o indica dónde están al desempaquetar.
Todavía no se ha probado el traslado de sesiones de Cowork.


Licencia
--------
Profile Manager for Claude, de Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Software libre y de código abierto bajo la Licencia Pública General
GNU, solo versión 3, con términos adicionales en la sección 7. Consulta LICENSE.txt y NOTICE.txt.
«Claude» es una marca de Anthropic. Anthropic no desarrolla, avala ni ofrece soporte para esta
aplicación.

La guía de usuario está en Consejos y preguntas frecuentes. En Acerca de puedes recuperar copias de
seguridad y sesiones eliminadas durante 7 días.
