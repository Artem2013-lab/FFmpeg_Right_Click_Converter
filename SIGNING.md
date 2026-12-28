# Code signing and SmartScreen

Releases of this project are **not signed**.

- SHA-256 sums and GitHub attestations help verify a download. They do not remove Windows
  warnings.
- A certificate identifies the publisher. A new signed file can still trigger SmartScreen
  until it builds reputation; EV certificates no longer skip this.
- Smart App Control can block unsigned files.
