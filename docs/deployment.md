# Deployment

How the production server is set up and run (D23, D24, D26). The steps are in order, from a new Oracle
VM to a running app. Backups (D27, #16) and automatic deploys (#15, part 3) are added to this guide in
their own PRs.

```
 phones/browsers ──HTTPS──► Caddy (80/443) ──► API (8080, not published) ──► PostgreSQL
                            network "edge" 172.30.0.0/24       network "data" (internal: no internet)
```

- `/opt/budget/compose.yaml` and `/opt/budget/Caddyfile` are copies of [`deploy/`](../deploy). They
  change only when you copy them over (step 6). A deploy changes nothing but the image that runs.
- `/etc/budget/app.env` and `/etc/budget/db.env` hold the secrets: root-owned, mode 0600, never in git.
- `/usr/local/sbin/deploy-budget` deploys an image by digest. It's the only thing the `deploy` user (and
  GitHub) can run.

Never paste a secret into a chat, an issue or a commit. Values like `<this>` in commands are placeholders.

## 1. Before you start

- **The VM:** Oracle Cloud, home region Bogotá. Shape VM.Standard.A1.Flex (Arm), 2 OCPU and 12 GB, with
  Ubuntu 24.04. Note its public IP.
- **DNS:** in Cloudflare, an `A` record `budget` → the VM's public IP, **DNS only** (grey cloud, D26). No
  `AAAA` record (D26).
- **On your PC:** the SSH key you gave Oracle when creating the VM.

## 2. Open the ports in Oracle's network

In the Oracle console, open the VM's subnet → **Security List** → **Add Ingress Rules**, source
`0.0.0.0/0`:

| Protocol | Port | Why |
| --- | --- | --- |
| TCP | 80 | Let's Encrypt certificate checks, and the redirect to HTTPS |
| TCP | 443 | The app |
| UDP | 443 | HTTP/3 (optional, faster on phones) |

Port 22 (SSH) is already open. Nothing else is needed: the API and the database are never published.

## 3. First login, time zone and automatic updates

```sh
ssh ubuntu@<vm-ip>
sudo apt update && sudo apt full-upgrade -y
sudo timedatectl set-timezone America/Bogota
sudo apt install -y unattended-upgrades
```

Have security updates install themselves, restart the services they touch (including SSH), and reboot at
4 a.m. when the kernel needs it:

```sh
sudo tee /etc/apt/apt.conf.d/52budget-upgrades > /dev/null <<'EOF'
Unattended-Upgrade::Automatic-Reboot "true";
Unattended-Upgrade::Automatic-Reboot-Time "04:00";
EOF
echo '$nrconf{restart} = "a";' | sudo tee /etc/needrestart/conf.d/50-budget.conf > /dev/null
sudo dpkg-reconfigure -f noninteractive unattended-upgrades
```

The containers come back on their own after a reboot (`restart: unless-stopped`).

## 4. Lock down SSH

Port 22 stays open to the internet, because deploys come over SSH (D26). So it accepts keys only, and
only two users:

```sh
sudo tee /etc/ssh/sshd_config.d/10-budget.conf > /dev/null <<'EOF'
PermitRootLogin no
PasswordAuthentication no
KbdInteractiveAuthentication no
AuthenticationMethods publickey
AllowUsers ubuntu deploy
MaxAuthTries 3

Match User deploy
    AllowTcpForwarding no
    X11Forwarding no
    PermitTTY no
EOF
sudo sshd -t && sudo systemctl reload ssh
```

**Keep this session open** and check from a second terminal that `ssh ubuntu@<vm-ip>` still works before
closing it.

## 5. Install Docker

From Docker's own repository (Ubuntu's package is older):

```sh
sudo install -m 0755 -d /etc/apt/keyrings
sudo curl -fsSL https://download.docker.com/linux/ubuntu/gpg -o /etc/apt/keyrings/docker.asc
echo "deb [arch=$(dpkg --print-architecture) signed-by=/etc/apt/keyrings/docker.asc] https://download.docker.com/linux/ubuntu $(. /etc/os-release && echo "$VERSION_CODENAME") stable" \
  | sudo tee /etc/apt/sources.list.d/docker.list > /dev/null
sudo apt update && sudo apt install -y docker-ce docker-ce-cli containerd.io docker-compose-plugin
sudo docker run --rm hello-world
```

Don't add anyone to the `docker` group: it's the same as root (D26). Use `sudo docker`.

## 6. The app's files

Copy the deploy files from the repository. Use a commit SHA, not `main`, so you know exactly what you
installed. Do the same later, whenever `deploy/` changes.

```sh
sha=<commit sha from GitHub>
base=https://raw.githubusercontent.com/jhonathann/BudgetManager/$sha/deploy
sudo mkdir -p /opt/budget
sudo curl -fsSLo /opt/budget/compose.yaml "$base/compose.yaml"
sudo curl -fsSLo /opt/budget/Caddyfile "$base/Caddyfile"
sudo curl -fsSLo /usr/local/sbin/deploy-budget "$base/deploy-budget"
sudo chown root:root /usr/local/sbin/deploy-budget && sudo chmod 0755 /usr/local/sbin/deploy-budget
```

Read what you downloaded (`less /usr/local/sbin/deploy-budget`) before you go on: it will run as root.

Now the secrets. These commands generate them on the server, so they never leave it:

```sh
sudo install -d -m 0700 /etc/budget
password=$(openssl rand -hex 24)
sudo install -m 0600 /dev/null /etc/budget/db.env
sudo install -m 0600 /dev/null /etc/budget/app.env
echo "POSTGRES_PASSWORD=$password" | sudo tee /etc/budget/db.env > /dev/null
sudo tee /etc/budget/app.env > /dev/null <<EOF
ConnectionStrings__Budget=Host=db;Database=budget;Username=budget;Password=$password
Auth__PairingCodeKey=$(openssl rand -base64 32)
Auth__AccessTokenKey=$(openssl rand -base64 32)
EOF
unset password
```

[`deploy/app.env.example`](../deploy/app.env.example) and [`deploy/db.env.example`](../deploy/db.env.example)
show the format.

**Changing a key later has effects.** A new `Auth__AccessTokenKey` signs everyone out for up to 15 minutes
(they sign in again on their own). A new `Auth__PairingCodeKey` only invalidates unused pairing codes.
Changing the database password means updating both files and running `docker compose up -d`.

## 7. The deploy user

GitHub will deploy as `deploy` (#15, part 3). That user can't log in or open a shell. Its key can only run
`deploy-budget`, which accepts nothing but an image digest (D26).

On your PC, create a key just for deploys:

```sh
ssh-keygen -t ed25519 -f budget-deploy -C "budget deploys from GitHub" -N ""
```

`budget-deploy.pub` goes on the server. `budget-deploy`, the private key, goes into GitHub in part 3; keep
it out of the repository and delete it from your PC afterwards.

On the server:

```sh
sudo adduser --disabled-password --gecos "" deploy
sudo install -d -m 0700 -o deploy -g deploy /home/deploy/.ssh
echo 'restrict,command="sudo /usr/local/sbin/deploy-budget" <contents of budget-deploy.pub>' \
  | sudo tee /home/deploy/.ssh/authorized_keys > /dev/null
sudo chown deploy:deploy /home/deploy/.ssh/authorized_keys && sudo chmod 0600 /home/deploy/.ssh/authorized_keys

sudo tee /etc/sudoers.d/deploy-budget > /dev/null <<'EOF'
Defaults!/usr/local/sbin/deploy-budget env_keep += "SSH_ORIGINAL_COMMAND"
deploy ALL=(root) NOPASSWD: /usr/local/sbin/deploy-budget
EOF
sudo chmod 0440 /etc/sudoers.d/deploy-budget && sudo visudo -c
```

Check from your PC: it must refuse anything but a digest.

```sh
ssh -i budget-deploy deploy@<vm-ip> 'ls /'   # → Usage: deploy-budget sha256:<64 hex digits>
```

## 8. First deploy and the first admin

Deploys come from GitHub once part 3 is in place: every merge to `main` publishes an image and runs
`deploy-budget` with its digest. Until then, or to deploy a specific image by hand:

```sh
sudo deploy-budget sha256:<digest of ghcr.io/jhonathann/budgetmanager>
```

It pulls the image, runs the migrations, starts everything, and checks `https://budget.jhonathann.com/health`.
The first deploy also gets the HTTPS certificate, which takes a few seconds.

Then create the first admin and pair your phone (D15). The command prints a pairing code valid for
10 minutes:

```sh
cd /opt/budget
sudo docker compose run --rm --entrypoint /app/admin/BudgetManager.Admin api bootstrap-admin "<your name>"
```

`add-member "<name>"` and `pair-device "<name>"` work the same way.

## Everyday operations

All from `/opt/budget`:

| Task | Command |
| --- | --- |
| What's running | `sudo docker compose ps` |
| API logs | `sudo docker compose logs --tail 100 -f api` |
| Deploy history | `journalctl -t deploy-budget` |
| Roll back | `sudo deploy-budget $(sudo sed -n 's/^BUDGET_IMAGE_DIGEST=//p' .env.previous)` |
| Restart everything | `sudo docker compose up -d` |
| New `deploy/` files | step 6 again with the new SHA, then `sudo docker compose up -d` |

**Rolling back after a migration:** `migrate` refuses to run an image older than the database's schema
(exit code 4, D26), so the deploy stops and the newer version keeps running. Fix forward instead, or
restore a backup taken before the migration (#16).

## Troubleshooting

- **The site doesn't load.** Check the DNS record (`nslookup budget.jhonathann.com`), the Security List
  (step 2) and `sudo docker compose logs caddy`. Caddy logs why a certificate failed, usually DNS not
  pointing here yet, or port 80 closed.
- **`deploy-budget` stops at migrate.** `sudo docker compose logs migrate` shows the one-line reason. Exit
  code 3 is a database problem (is `db` healthy? same password in both env files?). Exit code 4 is an image
  older than the database.
- **The API refuses to start** with a message about `ReverseProxy:Network`, a key or the connection string:
  `compose.yaml` or `/etc/budget/app.env` is incomplete. The message names the setting.
