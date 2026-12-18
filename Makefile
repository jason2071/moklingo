# MokLingo — Makefile (GNU Make 4.x, Windows)
#
#   make build        build the solution              (CONFIG=Debug by default)
#   make test         run unit tests
#   make run          run the app (Inspector = main window)
#   make run-tray     run the app hidden in the system tray
#   make publish      single-file self-contained Release exe  ->  artifacts/publish/MokLingo.exe
#   make spike        build the P0 spike CLI (spike/)
#   make clean        clean bin/obj + artifacts/publish
#   make rebuild      clean + build
#   make check        build + test
#
# Options:  CONFIG=Debug|Release   RID=win-x64|win-arm64

CONFIG ?= Debug
RID ?= win-x64
SOLUTION := MokLingo.slnx
APP_PROJECT := src/MokLingo.App/MokLingo.App.csproj
SPIKE_PROJECT := spike/MokLingo.Spike/MokLingo.Spike.csproj
PUBLISH_DIR := artifacts/publish

.DEFAULT_GOAL := help
# Recipes use ">" instead of TAB (GNU Make >= 3.82) so editors never break the file.
.RECIPEPREFIX = >

.PHONY: help build test run run-tray publish spike clean rebuild check

help:
>@echo "MokLingo - make targets:"
>@echo "  make build      build the solution, CONFIG=$(CONFIG)"
>@echo "  make test       run unit tests, CONFIG=$(CONFIG)"
>@echo "  make run        run the app - Inspector is the main window"
>@echo "  make run-tray   run the app hidden in the system tray"
>@echo "  make publish    single-file Release exe to $(PUBLISH_DIR)/MokLingo.exe, RID=$(RID)"
>@echo "  make spike      build the P0 spike CLI"
>@echo "  make clean      clean bin/obj and $(PUBLISH_DIR)"
>@echo "  make rebuild    clean + build"
>@echo "  make check      build + test"
>@echo "Options: CONFIG=Debug or Release, RID=win-x64 or win-arm64"

build:
>dotnet build $(SOLUTION) -c $(CONFIG) --nologo

test:
>dotnet test $(SOLUTION) -c $(CONFIG) --nologo

run: build
>dotnet run --project $(APP_PROJECT) -c $(CONFIG) --no-build

run-tray: build
>dotnet run --project $(APP_PROJECT) -c $(CONFIG) --no-build -- --tray

publish:
>dotnet publish $(APP_PROJECT) -c Release -r $(RID) --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $(PUBLISH_DIR) --nologo

spike:
>dotnet build $(SPIKE_PROJECT) -c $(CONFIG) --nologo

clean:
>dotnet clean $(SOLUTION) -c $(CONFIG) --nologo
>dotnet clean $(SPIKE_PROJECT) -c $(CONFIG) --nologo
>powershell -NoProfile -Command "if (Test-Path '$(PUBLISH_DIR)') { Remove-Item '$(PUBLISH_DIR)' -Recurse -Force }"

rebuild: clean build

check: build test
