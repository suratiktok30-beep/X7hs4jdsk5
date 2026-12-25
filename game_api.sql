-- Run once in Supabase SQL Editor (after schema.sql and panel_setup.sql).
CREATE EXTENSION IF NOT EXISTS http WITH SCHEMA extensions;
CREATE TABLE IF NOT EXISTS game_sessions (token_hash TEXT PRIMARY KEY, discord_id TEXT NOT NULL, expires_at TIMESTAMPTZ NOT NULL);
ALTER TABLE game_sessions ENABLE ROW LEVEL SECURITY;

-- who is calling? asks Discord, and only accepts logins made through YOUR Discord app
CREATE OR REPLACE FUNCTION game_who(p_token TEXT) RETURNS TEXT LANGUAGE plpgsql SECURITY DEFINER SET search_path = public, extensions AS $$
DECLARE v_hash TEXT := encode(sha256(convert_to(p_token,'UTF8')),'hex'); v_id TEXT; v_res extensions.http_response; v_me JSONB;
BEGIN
  SELECT discord_id INTO v_id FROM game_sessions WHERE token_hash = v_hash AND expires_at > now();
  IF v_id IS NOT NULL THEN RETURN v_id; END IF;
  SELECT * INTO v_res FROM extensions.http(('GET','https://discord.com/api/v10/oauth2/@me',
    ARRAY[extensions.http_header('Authorization','Bearer '||p_token)],NULL,NULL)::extensions.http_request);
  IF v_res.status <> 200 THEN RAISE EXCEPTION 'discord login rejected'; END IF;
  v_me := v_res.content::jsonb;
  IF v_me->'application'->>'id' IS DISTINCT FROM '1584485857602179175' THEN RAISE EXCEPTION 'wrong discord app'; END IF;
  v_id := v_me->'user'->>'id';
  IF v_id IS NULL THEN RAISE EXCEPTION 'no discord user'; END IF;
  DELETE FROM game_sessions WHERE expires_at <= now();
  INSERT INTO game_sessions VALUES (v_hash, v_id, now() + interval '10 minutes')
    ON CONFLICT (token_hash) DO UPDATE SET expires_at = EXCLUDED.expires_at;
  RETURN v_id;
END $$;

CREATE OR REPLACE FUNCTION game_auction(a auctions) RETURNS JSONB LANGUAGE sql SECURITY DEFINER SET search_path = public AS $$
  SELECT jsonb_build_object('trade_id',a.trade_id,'seller',a.seller_club_id,'start',a.starting_bid,'bn',a.buy_now_price,
    'bid',a.current_bid,'high',a.high_bidder_club_id,'secs',greatest(0,extract(epoch FROM a.expires_at-now())::bigint),
    'status',a.status,'item',(SELECT to_jsonb(i) FROM items i WHERE i.id=a.item_id)) $$;

CREATE OR REPLACE FUNCTION game_settle() RETURNS INT LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
DECLARE a auctions; n INT := 0;
BEGIN
  FOR a IN SELECT * FROM auctions WHERE status='active' AND expires_at<=now() FOR UPDATE SKIP LOCKED LOOP
    IF a.high_bidder_club_id > 0 THEN
      IF a.seller_club_id > 0 THEN UPDATE clubs SET coins=coins+a.current_bid WHERE id=a.seller_club_id; END IF;
      UPDATE items SET club_id=a.high_bidder_club_id, pile='unassigned', owners=owners+1 WHERE id=a.item_id;
      UPDATE auctions SET status='sold' WHERE trade_id=a.trade_id;
    ELSE
      UPDATE auctions SET status='expired' WHERE trade_id=a.trade_id;
    END IF;
    n := n + 1;
  END LOOP;
  RETURN n;
END $$;

-- the only door players have. The club is always taken from the Discord login, never from the request.
CREATE OR REPLACE FUNCTION game_api(p_token TEXT, p_action TEXT, p JSONB DEFAULT '{}') RETURNS JSONB
LANGUAGE plpgsql SECURITY DEFINER SET search_path = public AS $$
DECLARE v_did TEXT := game_who(p_token); v_uid BIGINT; v_me BIGINT; v_banned BOOLEAN; v_n BIGINT; v_have BIGINT; v_amt BIGINT;
  v_item BIGINT := (p->>'item')::bigint; a auctions; v_now BOOLEAN; v_out JSONB;
BEGIN
  IF p_action = 'ensure_club' THEN
    INSERT INTO users(username,persona_name) VALUES('discord:'||v_did, left(p->>'persona',32))
      ON CONFLICT(username) DO UPDATE SET persona_name=EXCLUDED.persona_name RETURNING id INTO v_uid;
    INSERT INTO clubs(user_id,club_name,club_abbr) VALUES(v_uid, left(p->>'club',32), upper(left(p->>'club',3)))
      ON CONFLICT(user_id) DO UPDATE SET club_name=clubs.club_name RETURNING id INTO v_me;
    RETURN to_jsonb(v_me);
  END IF;

  SELECT c.id, u.is_banned INTO v_me, v_banned FROM users u JOIN clubs c ON c.user_id=u.id WHERE u.username='discord:'||v_did;
  IF v_me IS NULL THEN RAISE EXCEPTION 'no club'; END IF;
  IF p_action = 'touch' THEN
    UPDATE users SET last_seen=now() WHERE username='discord:'||v_did;
    RETURN to_jsonb(v_banned);
  END IF;
  IF v_banned THEN RAISE EXCEPTION 'banned'; END IF;

  CASE p_action
  WHEN 'coins' THEN
    RETURN (SELECT to_jsonb(coins) FROM clubs WHERE id=v_me);
  WHEN 'add_coins' THEN
    v_amt := (p->>'delta')::bigint;
    IF v_amt > 500000 THEN RAISE EXCEPTION 'amount too large'; END IF;
    UPDATE clubs SET coins=coins+v_amt WHERE id=v_me AND coins+v_amt>=0 RETURNING coins INTO v_n;
    RETURN jsonb_build_object('coins', v_n);
  WHEN 'packs' THEN
    RETURN (SELECT coalesce(jsonb_agg(to_jsonb(k) ORDER BY k.pack_id),'[]') FROM packs k WHERE is_active);
  WHEN 'item' THEN
    RETURN jsonb_build_object('row', (SELECT to_jsonb(i) FROM items i WHERE i.id=v_item AND i.club_id=v_me));
  WHEN 'inbox' THEN
    PERFORM game_settle();
    RETURN (SELECT coalesce(jsonb_agg(to_jsonb(i) ORDER BY i.id),'[]') FROM items i WHERE i.club_id=v_me AND i.pile='unassigned');
  WHEN 'claim' THEN
    UPDATE items SET pile='club' WHERE id=v_item AND club_id=v_me
      AND NOT EXISTS (SELECT 1 FROM auctions x WHERE x.item_id=v_item AND x.status='active');
    RETURN 'true';
  WHEN 'insert_item' THEN
    INSERT INTO items(club_id,asset_id,definition_id,rating,rareflag,position,pile)
    VALUES(v_me,(p->>'asset')::bigint,(p->>'def')::bigint,least(greatest((p->>'rating')::int,1),99),(p->>'rare')::int,left(p->>'pos',4),'club')
    RETURNING id INTO v_n;
    RETURN to_jsonb(v_n);
  WHEN 'gifts' THEN
    WITH g AS (UPDATE pack_gifts SET delivered=TRUE WHERE club_id=v_me AND NOT delivered RETURNING name,bio,cards,rare,mode,qty)
    SELECT coalesce(jsonb_agg(to_jsonb(g)),'[]') INTO v_out FROM g;
    RETURN v_out;
  WHEN 'settle' THEN
    RETURN to_jsonb(game_settle());
  WHEN 'list' THEN
    IF (p->>'start')::bigint <= 0 OR (p->>'bn')::bigint < 0 OR (p->>'secs')::int NOT BETWEEN 60 AND 259200 THEN RAISE EXCEPTION 'bad listing'; END IF;
    UPDATE items SET pile='trade' WHERE id=v_item AND club_id=v_me AND NOT untradeable AND pile IN ('club','unassigned','trade');
    IF NOT FOUND THEN RETURN jsonb_build_object('id', NULL); END IF;
    UPDATE auctions SET status='expired' WHERE item_id=v_item AND status='active' AND expires_at<=now();
    INSERT INTO auctions(item_id,seller_club_id,starting_bid,buy_now_price,expires_at)
    VALUES(v_item,v_me,(p->>'start')::bigint,(p->>'bn')::bigint,now()+make_interval(secs=>(p->>'secs')::int)) RETURNING trade_id INTO v_n;
    RETURN jsonb_build_object('id', v_n);
  WHEN 'search' THEN
    RETURN (SELECT coalesce(jsonb_agg(game_auction(s.au) ORDER BY (s.au).expires_at),'[]') FROM (
      SELECT x AS au FROM auctions x JOIN items i ON i.id=x.item_id WHERE x.status='active' AND x.expires_at>now()
        AND (coalesce(p->>'minb','')='' OR x.starting_bid>=(p->>'minb')::bigint)
        AND (coalesce(p->>'maxb','')='' OR greatest(x.starting_bid,x.current_bid)<=(p->>'maxb')::bigint)
        AND (coalesce(p->>'micr','')='' OR x.buy_now_price>=(p->>'micr')::bigint)
        AND (coalesce(p->>'macr','')='' OR (x.buy_now_price<=(p->>'macr')::bigint AND x.buy_now_price>0))
        AND (coalesce(p->>'maskedDefId','')='' OR i.asset_id=(p->>'maskedDefId')::bigint)
        AND (coalesce(p->>'pos','')='' OR i.position=p->>'pos')
      ORDER BY x.expires_at LIMIT least(coalesce((p->>'num')::int,21),50) OFFSET coalesce((p->>'start')::int,0)) s);
  WHEN 'tradepile' THEN
    PERFORM game_settle();
    RETURN (SELECT coalesce(jsonb_agg(game_auction(x) ORDER BY x.expires_at),'[]') FROM auctions x JOIN items i ON i.id=x.item_id
      WHERE x.seller_club_id=v_me AND i.club_id=v_me AND i.pile='trade' AND x.status IN ('active','expired')
      AND x.trade_id=(SELECT max(y.trade_id) FROM auctions y WHERE y.item_id=x.item_id));
  WHEN 'watchlist' THEN
    PERFORM game_settle();
    RETURN (SELECT coalesce(jsonb_agg(game_auction(x) ORDER BY x.expires_at),'[]') FROM auctions x JOIN items i ON i.id=x.item_id
      WHERE x.high_bidder_club_id=v_me AND (x.status='active' OR (x.status='sold' AND i.club_id=v_me AND i.pile='unassigned')));
  WHEN 'bid' THEN
    v_amt := (p->>'bid')::bigint;
    SELECT * INTO a FROM auctions WHERE trade_id=(p->>'trade')::bigint FOR UPDATE;
    IF NOT FOUND THEN RETURN '{"res":"NotFound","coins":0}'; END IF;
    IF a.status<>'active' OR a.expires_at<=now() THEN RETURN '{"res":"Closed","coins":0}'; END IF;
    IF a.seller_club_id=v_me THEN RETURN '{"res":"OwnAuction","coins":0}'; END IF;
    IF v_amt IS NULL OR v_amt<=0 THEN RETURN '{"res":"TooLow","coins":0}'; END IF;
    v_now := a.buy_now_price>0 AND v_amt>=a.buy_now_price;
    IF v_now THEN v_amt := a.buy_now_price;
    ELSIF v_amt < (CASE WHEN a.current_bid=0 THEN a.starting_bid ELSE a.current_bid + CASE
        WHEN a.current_bid<1000 THEN 50 WHEN a.current_bid<10000 THEN 100 WHEN a.current_bid<50000 THEN 250
        WHEN a.current_bid<100000 THEN 500 ELSE 1000 END END) THEN RETURN '{"res":"TooLow","coins":0}';
    END IF;
    PERFORM 1 FROM clubs WHERE id IN (v_me, a.high_bidder_club_id, a.seller_club_id) ORDER BY id FOR UPDATE;
    SELECT coins INTO v_have FROM clubs WHERE id=v_me;
    IF a.high_bidder_club_id=v_me THEN v_have := v_have + a.current_bid; END IF;
    IF v_have < v_amt THEN RETURN jsonb_build_object('res','NoCoins','coins',v_have); END IF;
    IF a.high_bidder_club_id>0 THEN UPDATE clubs SET coins=coins+a.current_bid WHERE id=a.high_bidder_club_id; END IF;
    UPDATE clubs SET coins=coins-v_amt WHERE id=v_me RETURNING coins INTO v_n;
    IF v_now THEN
      IF a.seller_club_id>0 THEN UPDATE clubs SET coins=coins+v_amt WHERE id=a.seller_club_id; END IF;
      UPDATE items SET club_id=v_me, pile='unassigned', owners=owners+1 WHERE id=a.item_id;
    END IF;
    UPDATE auctions SET current_bid=v_amt, high_bidder_club_id=v_me, status=CASE WHEN v_now THEN 'sold' ELSE status END WHERE trade_id=a.trade_id;
    RETURN jsonb_build_object('res', CASE WHEN v_now THEN 'BoughtNow' ELSE 'Ok' END, 'coins', v_n);
  ELSE
    RAISE EXCEPTION 'unknown action';
  END CASE;
END $$;

REVOKE EXECUTE ON FUNCTION game_who(TEXT), game_auction(auctions), game_settle(), game_api(TEXT,TEXT,JSONB) FROM PUBLIC, anon, authenticated;
GRANT EXECUTE ON FUNCTION game_api(TEXT,TEXT,JSONB) TO anon, authenticated;
