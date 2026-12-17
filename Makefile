# DubStemMix for Windows — every task goes through this file.
#
# GNU make is optional: on a clean Windows machine use `.\make.cmd <target>`
# (or `.\make.ps1 <target>`), which implements the same targets in PowerShell.
#
# Override anything on the command line, e.g.:
#   make test CONFIG=Release
#   make package VERSION=0.3.0

DOTNET ?= $(if $(wildcard .dotnet/dotnet.exe),.dotnet/dotnet.exe,$(if $(wildcard ../.dotnet/dotnet.exe),../.dotnet/dotnet.exe,dotnet))
SOLUTION := DubStemMix.sln
APP := src/DubStemMix.App/DubStemMix.App.csproj
TESTS := tests/DubStemMix.Core.Tests/DubStemMix.Core.Tests.csproj
CONFIG ?= Debug
RUNTIME ?= win-x64
VERSION ?= 0.3.0
PUBLISH_DIR := artifacts/publish/$(RUNTIME)
EXE := $(PUBLISH_DIR)/DubStemMix.exe
ZIP := artifacts/DubStemMix-$(VERSION)-$(RUNTIME).zip
PROJECT ?=

.DEFAULT_GOAL := help
.PHONY: help restore build test run run-exe format format-check check publish package clean info

help:
	@echo "DubStemMix for Windows"
	@echo ""
	@echo "  make restore       Restore NuGet packages (lock files respected)"
	@echo "  make build         Build the solution ($(CONFIG))"
	@echo "  make test          Run the unit tests ($(CONFIG))"
	@echo "  make run           Run the app from source ($(CONFIG))"
	@echo "  make run-exe       Run the published exe ($(PUBLISH_DIR))"
	@echo "  make format        Format the C# sources with dotnet format"
	@echo "  make format-check  Fail if the C# sources are not formatted"
	@echo "  make check         Format check + build + tests (the CI gate)"
	@echo "  make publish       Self-contained single-file build in $(PUBLISH_DIR)"
	@echo "  make package       Publish and zip: $(ZIP)"
	@echo "  make clean         Remove bin, obj and artifacts"
	@echo "  make info          Print the .NET SDK and OS in use"
	@echo ""
	@echo "  DOTNET=$(DOTNET)"
	@echo "  Run with a project: make run-exe PROJECT=\"C:\\path\\song.dubstem\""

restore:
	$(DOTNET) restore $(SOLUTION)

build: restore
	$(DOTNET) build $(SOLUTION) -c $(CONFIG) --no-restore

test:
	$(DOTNET) test $(TESTS) -c $(CONFIG) --logger "console;verbosity=normal"

run:
	$(DOTNET) run --project $(APP) -c $(CONFIG)

# Starts the last published executable in a new process and returns. Run `make publish`
# first if the exe is missing or the source changed.
run-exe:
	@powershell -NoProfile -ExecutionPolicy Bypass -File make.ps1 run-exe -Runtime "$(RUNTIME)" $(if $(PROJECT),-Project "$(PROJECT)",)

format:
	$(DOTNET) format $(SOLUTION)

format-check:
	$(DOTNET) format $(SOLUTION) --verify-no-changes

check: format-check build test

publish:
	$(DOTNET) publish $(APP) -c Release -r $(RUNTIME) --self-contained true \
		-o $(PUBLISH_DIR) \
		-p:PublishSingleFile=true \
		-p:IncludeNativeLibrariesForSelfExtract=true \
		-p:DebugType=None \
		-p:DebugSymbols=false \
		-p:Version=$(VERSION)

package: publish
	powershell -NoProfile -ExecutionPolicy Bypass -Command \
		"New-Item -ItemType Directory -Force -Path 'artifacts' | Out-Null; \
		 Get-ChildItem -Path '$(PUBLISH_DIR)' -File | Where-Object { $$_.Extension -in '.pdb','.lib' } | Remove-Item -Force; \
		 Compress-Archive -Path '$(PUBLISH_DIR)/*' -DestinationPath '$(ZIP)' -Force"
	@echo "Package: $(ZIP)"

clean:
	powershell -NoProfile -ExecutionPolicy Bypass -Command \
		"Get-ChildItem -Path 'src','tests' -Recurse -Directory -Include bin,obj -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue; \
		 Remove-Item -Path 'artifacts' -Recurse -Force -ErrorAction SilentlyContinue"

info:
	@echo "OS: $(OS)"
	$(DOTNET) --info
