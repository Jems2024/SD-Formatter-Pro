# SD Formatter Pro

**SD Formatter Pro** es una aplicación de escritorio nativa para Windows 10 y 11 (x64) desarrollada en **C#**, **.NET 8** y **WPF** bajo arquitectura **MVVM**. Está diseñada para formatear múltiples tarjetas SD y microSD de forma simultánea, rápida y con una estricta capa de seguridad física contra formateos accidentales de discos internos.

---

## 🚀 Características Principales

* **Formateo por Lotes Escalable:** Diseñado para formatear simultáneamente lotes de 10, 20, 30 o más tarjetas de memoria a través de lectores USB y hubs.
* **Procesamiento Concurrente Controlado:** Ejecución en paralelo con límite configurable (`MaxParallelFormats = 4` por defecto) mediante `SemaphoreSlim` para no saturar los concentradores USB.
* **Motor Nativo Aislado por Proceso (`format.com` + respaldo `Format-Volume`):** Formateo seguro por volumen en paralelo mediante procesos nativos independientes sin contención entre tarjetas, con lectura de progreso y terminación limpia al cancelar.
* **Extracción Segura Automática:** Vaciado de caché física (`FlushFileBuffers`) y opción de desmontaje/expulsión segura (`FSCTL_LOCK_VOLUME` + `IOCTL_STORAGE_EJECT_MEDIA`) dejando las tarjetas en estado **`✓ Lista para retirar`**.
* **Auto-numeración de Lotes (`01, 02…`):** Etiquetado correlativo opcional (ej. `BODA_01`, `BODA_02`…) con sanitización y ajuste automático de longitud (`11` caracteres en `FAT32`, `15` en `exFAT`).
* **Detección Automática en Caliente (Hot-Swap Reactivo):** Escucha eventos nativos de Windows (`WM_DEVICECHANGE`) con *debounce* inteligente para detectar inserciones y extracciones al instante con consumo de CPU casi nulo en reposo.
* **Diseño Minimalista Estilo Apple (`WindowChrome`):** Barra superior integrada en el lienzo `#F5F5F7`, esquinas redondeadas nativas DWM en Windows 11, iconos compactos con animación fluida a 60 FPS y confirmación persistente tras formatear.
* **Sistemas de Archivo Flexibles:**
  * **exFAT:** Recomendado y predeterminado para tarjetas de 64 GB o superiores (SDXC/SDUC).
  * **FAT32:** Compatible con tarjetas clásicas o consolas/cámaras (SDSC/SDHC).
  * **AUTO:** Selección inteligente según la capacidad del dispositivo ($\le 32\text{ GB} \rightarrow \text{FAT32}$; $> 32\text{ GB} \rightarrow \text{exFAT}$).
* **Verificación Post-Formateo:** Comprobación de montaje del volumen y prueba de escritura/lectura antes de confirmar el éxito.
* **Modo Desarrollador (DRY RUN):** Permite simular todo el flujo de concurrencia y tiempos sin alterar datos físicos.
* **Registro e Historial Local:** Historial de operaciones y logs estructurados en `%LOCALAPPDATA%\SDFormatterPro\` sin almacenar contenido de usuario.

---

## 🛡️ Capa de Seguridad (Protección de Discos)

La seguridad es la máxima prioridad del software. La función centralizada `IsSafeFormattingTarget` evalúa 10 compuertas de seguridad:

1. **Unidad del Sistema Operativo:** Bloqueo incondicional de la unidad `C:` y de la raíz de Windows.
2. **Bandera `IsBoot`:** Verificación en el subsistema de almacenamiento de Windows.
3. **Bandera `IsSystem`:** Protección de particiones y discos del sistema operativo.
4. **Protección de Disco Físico 0:** Exclusión total del disco principal del sistema.
5. **Comprobación de Bus (`BusType`):** Exclusivamente se admiten buses extraíbles (`USB`, `SD`, `MMC`, `SBP`). Buses internos (`SATA`, `NVMe`, `SAS`, `RAID`) quedan excluidos.
6. **Tipo de Medio (`MediaType`):** Obligatoriedad de reporte de medio extraíble (*Removable Media*).
7. **SSDs y HDDs Externos USB:** Los discos fijos USB o con modelos identificados como discos duros externos (ej. *Samsung T7, WD Passport, SanDisk Extreme SSD*) requieren revisión y no se seleccionan automáticamente.
8. **Protección contra Escritura:** Detección de pestañas de bloqueo de hardware (`🔒 Protegida contra escritura`).
9. **Ranuras Vacías:** Identificación de lectores multicarta sin medios insertados.
10. **Revalidación Pre-Formateo:** Inmediatamente antes de formatear cada tarjeta, se revalida la identidad física (capacidad, número de serie y disco físico). Si la tarjeta fue cambiada en caliente, la operación se cancela.

---

## 🛠️ Tecnologías y Arquitectura

* **Lenguaje:** C# 12 / .NET 8.0 (`net8.0-windows`)
* **Framework UI:** Windows Presentation Foundation (WPF) con aceleración por hardware y compatibilidad Per-Monitor V2 DPI.
* **Patrón de Diseño:** MVVM (Model - View - ViewModel)
* **APIs de Almacenamiento:** WMI / CIM (`System.Management`), Win32 Storage Management y PowerShell Automation APIs sanitizadas.
* **Empaquetado:** Instalador nativo de Windows generado con Inno Setup 6.

---

## 💻 Compilación e Instalación

### Requisitos de Desarrollo
* Windows 10 o Windows 11 (64-bit)
* SDK de .NET 8.0+
* Inno Setup 6 (para generar el instalador `.exe`)

### Compilación y Empaquetado Automático
Para ejecutar las pruebas unitarias de seguridad y compilar el instalador:

```powershell
powershell -ExecutionPolicy Bypass -File installer/build-installer.ps1
```

El script generará el instalador listo para usar en:
`SDFormatterPro_Setup_v1.0.0.exe`

### Ejecución de Pruebas Unitarias
```powershell
dotnet test tests/SDFormatterPro.Tests/SDFormatterPro.Tests.csproj
```

---

## 📄 Licencia

Uso libre y profesional para formateo y mantenimiento de tarjetas de memoria.
