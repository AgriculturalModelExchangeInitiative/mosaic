# MOSAIC

MOSAIC is a CROP2ML simulator: it assembles crop model components into a model, runs it on an experiment, and shows its
results.

> **Prototype.** File formats and names can still change, without conversion of older files.

## What is here

| Folder | What |
|---|---|
| `Code/mosaic-platform` | the simulator: components, step order, simulation, project files, outputs, ICASA import |
| `Code/mosaic-ui` | the Windows application |
| `Code/mosaic-console` | the command line |
| `packages` | the installed CROP2ML packages: empty |
| `models` | the models a project can start from: empty |
| `projects` | your projects: empty, and ignored by git |

MOSAIC comes with **no model, no component and no project**. You install the CROP2ML packages you need and build your model from them.

## Build

Requires the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) or later. The application runs on Windows.

```
dotnet build Mosaic.sln -c Release
Code/mosaic-ui/bin/Release/net8.0-windows/mosaic-ui.exe
```

## The files

| File | What |
|---|---|
| `<project>.experiment.json` | the experiment: sites, soils, managements, treatments, observations |
| `<project>.crop.json` | the parameters of its species and varieties |
| `<name>.model.xml` | the model: its components and their settings |
| `<name>.outputs.txt` | the tables the model writes |
| `<name>.<kind>.obs.txt` | observations: `summary`, `canopy`, `canopyLayers`, `soilLayers` or `rootLayers` |
| `<Package>.component.xml` | how a package plugs into the simulator |

The tables are written in Parquet; `mosaic-console -csv <folder>` turns them into CSV. The JSON schemas are in
`Code/mosaic-platform/Registry/formats`.

## Origin

MOSAIC grew out of a wheat simulation platform developed at INRAE. No crop model is part of this repository.
