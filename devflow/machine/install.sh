#!/bin/sh
# Installs Dev flow's machine program, devflow-machine, on this Mac or Linux machine. "Add a
# machine" on Dev flow's Machines tab shows the command that runs it:
#
#   curl -fsSL '<address>/devflow/machine/install.sh' | sh -s -- '<address>' '<code>'
#
# Served by Dev flow at /devflow/machine/install.sh; the installing itself comes next.
set -eu

cat >&2 <<'USAGE'
Usage:
  sh install.sh <address> <code>   install the machine program and enrol this machine with a code from "Add a machine" in Dev flow
USAGE
exit 2
