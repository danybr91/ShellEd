# ShellEd

Editor del menú contextual de Windows (el del botón derecho), tanto del clásico como del moderno de Windows 11.

> [!NOTE]
> **Desarrollo asistido por IA:** en el desarrollo de esta aplicación se han utilizado herramientas de inteligencia artificial como apoyo. Peso estimado de cada autor por área:

| Área | Desarrollador | Claude Opus 5.6 |
|------|-----:|-----:|
| Requisitos e ideas de producto | 80 % | 20 % |
| Diagnóstico de problemas | 24 % | 76 % |
| Decisiones de diseño | 45 % | 55 % |
| Código escrito | 28 % | 72 % |
| Pruebas y detección de fallos | 45 % | 55 % |
| Control del proceso (plan, commits, alcance) | 55 % | 45 % |

![Ventana principal de ShellEd](docs/captura.png)

## Qué permite

- Crear, editar, duplicar, mover, ordenar y quitar comandos y submenús (un nivel) para archivos, carpetas y el fondo del Escritorio.
- Limitar un comando o un menú a una extensión, por ejemplo `.json`.
- Mostrar u ocultar las entradas que añaden otros programas.
- Ver el resultado en la vista previa antes de tocar Windows.
- Recuperar lo que se ha quitado.

## Cómo se usa

1. Elige **Clásico** o **Moderno** en la vista previa. Cada entrada sale solo en el menú donde se crea.
2. Elige dónde va a salir: **Archivo**, **Carpeta** o **Escritorio**. En Archivo puedes ver una extensión concreta.
3. Selecciona una entrada en la vista previa, o crea una con **Nuevo elemento**.
4. Rellena el nombre, el ejecutable, los parámetros y, si quieres, el icono. `"%v"` es el archivo o la carpeta sobre el que se abre el menú, y también vale en el fondo de una carpeta y en el Escritorio; `"%1"` solo vale en archivos y carpetas.
5. Pulsa **Guardar menú** (Ctrl+S). Hasta entonces los cambios del menú no se aplican en Windows, y puedes usar **Deshacer** (Ctrl+Z) y **Rehacer** (Ctrl+Y).

Otras opciones:

- **Extensiones:** muestra u oculta las entradas de otros programas. No se pueden editar.
- **Entradas quitadas:** recupera una entrada o elimínala definitivamente. Eliminarla no se puede deshacer.
- **Configuración:** iconos de la vista previa, certificado del menú moderno y lista de lo añadido con ShellEd. Lo que quites desde esa lista se aplica al momento.
- **Ejecutar como administrador:** para cambiar entradas creadas para todo el equipo. En el menú clásico, lo que guardes así también será para todos los usuarios.

## Menú moderno

- Necesita Windows 11 de 64 bits (x64).
- La primera vez hay que instalar el certificado de ShellEd, y Windows pide permiso de administrador.
- Admite hasta 100 entradas o submenús propios de primer nivel.
- Solo puede abrir programas, no archivos `.bat` ni `.cmd`.
- Windows decide el orden final de las entradas.

## Compilar

Hace falta el [SDK de .NET 10](https://dotnet.microsoft.com/download) en Windows.

```powershell
dotnet build src\ShellEd.sln -c Release
```

El programa queda en `src\ShellEd\bin\Release\net10.0-windows\ShellEd.exe` y necesita el resto de esa carpeta, incluida `componente`, para el menú moderno.
