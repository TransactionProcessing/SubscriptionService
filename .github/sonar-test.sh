#!/usr/bin/env bash
set -euo pipefail

if [ "$GITHUB_EVENT_NAME" = "pull_request" ] || [ "$GITHUB_EVENT_NAME" = "push" ]; then
  mkdir -p TestResults/sonar
  for project in \
    "tests/SubscriptionService.Tests/SubscriptionService.Tests.csproj"; do
    report="$GITHUB_WORKSPACE/TestResults/sonar/$(basename "$project" .csproj).xml"
    dotnet-coverage collect "dotnet test $project --configuration Release --no-build --no-restore" --output-format xml --output "$report"
    if [ ! -s "$report" ]; then
      echo "Coverage report missing for $project" >&2
      exit 1
    fi
  done
fi
