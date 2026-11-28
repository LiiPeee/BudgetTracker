-- Uma sessão por aparelho: entrar no celular não derruba a web. Só acrescenta; a coluna
-- account.refreshtoken continua para quem entrou antes desta versão (vale uma renovação).
CREATE TABLE IF NOT EXISTS session (
    id         bigserial   PRIMARY KEY,
    accountid  bigint      NOT NULL,
    tokenhash  varchar(64) NOT NULL,
    createdat  timestamptz NOT NULL DEFAULT now(),
    updatedat  timestamptz,
    expiresat  timestamptz NOT NULL,
    revokedat  timestamptz,
    CONSTRAINT fk_session_account FOREIGN KEY (accountid) REFERENCES account (id) ON DELETE CASCADE
);

CREATE INDEX IF NOT EXISTS idx_session_accountid ON session (accountid);
