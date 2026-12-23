#!/bin/sh
# Builds the light app (32 bit: -p:Processori=android-arm) and installs it on the phone attached with USB debugging. From the repo root.
A="$(cygpath -m "$LOCALAPPDATA")/Android"
dotnet build src/Ripieno.Android -c Release -p:Processori=android-arm -p:AndroidSdkDirectory=$A/Sdk -p:JavaSdkDirectory=$A/jdk 2>&1 | grep -E "error|Errori|Tempo" | cut -c1-400 | sort -u
adb install -r src/Ripieno.Android/bin/Release/net10.0-android/it.ripieno.light-Signed.apk | tail -1
