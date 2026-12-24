const $ = (id) => {
  return document.getElementById(id);
};

// 侧栏只保存摘要；当前对话单独加载消息。空白草稿第一次成功回答后才写入数据库。
const state = { chats: [], current: draft(), image: null, busy: false, sending: false };
const sidebar = $('sidebar');

function draft() {
  return { id: null, version: 0, title: '新的对话', messages: [] };
}

function clearComposer() {
  state.image = null;
  $('preview').hidden = true;
  $('previewImage').removeAttribute('src');
  $('imageInput').value = '';
  $('prompt').value = '';
}

function showStatus(message = '') {
  $('status').textContent = message;
  $('status').hidden = !message;
}

function newChat() {
  state.current = draft();
  clearComposer();
  showStatus();
  sidebar.classList.remove('open');
  render();
}

async function requestJson(url, options = {}) {
  const response = await fetch(url, { cache: 'no-store', ...options });
  if (response.status === 204) {
    return;
  }

  if (!response.ok) {
    const error = await response.json().catch(() => {
      return null;
    });
    throw new Error(error?.detail || error?.error || '请求失败，请刷新列表后重试。');
  }

  return response.json();
}

async function openChat(id, keepDraft = false) {
  const data = await requestJson('/api/conversations/' + id);
  state.current = { ...data.conversation, messages: data.messages };
  if (!keepDraft) {
    clearComposer();
  }
  sidebar.classList.remove('open');
}

async function runHistoryAction(action) {
  if (state.busy) {
    return;
  }

  state.busy = true;
  showStatus();
  render();
  try {
    await action();
  } catch (error) {
    showStatus(error.message || '读取历史记录失败，请检查本地服务。');
  } finally {
    state.busy = false;
    render();
  }
}

async function refreshHistory(initial = false) {
  state.chats = await requestJson('/api/conversations');
  const selected = state.chats.find((chat) => {
    return chat.id === state.current.id;
  });
  if (selected) {
    await openChat(selected.id, true);
  } else if (initial && state.chats.length) {
    await openChat(state.chats[0].id);
  } else if (state.current.id) {
    state.current = draft();
    showStatus('原对话已删除。继续发送会创建新对话。');
  }
}

async function deleteChat() {
  const chat = state.current;
  if (
    !chat.id ||
    !confirm('删除「' + chat.title + '」及全部消息？所有设备都会失去这段记录，无法撤销。')
  ) {
    return;
  }

  await runHistoryAction(async () => {
    await requestJson(`/api/conversations/${chat.id}?version=${chat.version}`, {
      method: 'DELETE',
    });
    state.chats = state.chats.filter((item) => {
      return item.id !== chat.id;
    });
    newChat();
  });
}

function describeToolRun({ name, output, viaMcp, mcpTransport }) {
  const transport = { Stdio: 'STDIO', StreamableHttp: 'Streamable HTTP' }[mcpTransport];
  const mcpLabel = transport ? `MCP 计算器（${transport}）` : 'MCP 计算器';
  const labels = {
    calculate: viaMcp ? mcpLabel : '本地计算器',
    lookup_word: '英语词典',
    date_math: '日期计算',
    search_knowledge: '教材检索',
  };
  const label = labels[name] ?? name;

  if (output.error) {
    const input = output.query ?? output.word;
    const prefix = input ? input + ' · ' : '';
    return label + '提示：' + prefix + output.error;
  }

  switch (name) {
    case 'search_knowledge': {
      const headings = output.sections.map((section) => {
        return section.heading;
      });
      return `${label}「${output.query}」\n命中小节：${headings.join('、')}`;
    }
    case 'calculate':
      return `${label}：${output.expression} = ${output.result}`;
    case 'lookup_word':
      return `${label}：${output.word} · ${output.meaning}\n${output.example}`;
    case 'date_math': {
      const date = `${output.date}（${output.weekday} / ${output.weekdayEnglish}）`;
      if (output.days == null) {
        return `${label}：${date}`;
      }

      if (output.days === 0) {
        return `${label}：${date}，相差 0 天`;
      }

      const direction = output.days > 0 ? '后' : '前';
      return `${label}：${output.start} 往${direction} ${Math.abs(output.days)} 天 → ${date}`;
    }
    default:
      return label;
  }
}

function render() {
  $('conversations').replaceChildren();

  if (!state.chats.length) {
    const empty = document.createElement('p');
    empty.className = 'history-empty';
    empty.textContent = state.busy ? '请稍候…' : '第一组问答完成后会保存在这里。';
    $('conversations').append(empty);
  }

  for (const chat of state.chats) {
    const button = document.createElement('button');
    button.className = 'conversation' + (chat.id === state.current.id ? ' active' : '');
    button.textContent = chat.title;
    button.title = chat.title;
    button.disabled = state.busy;
    button.onclick = () => {
      runHistoryAction(async () => {
        await openChat(chat.id);
      });
    };
    $('conversations').append(button);
  }

  $('deleteChat').hidden = !state.current.id;
  $('chatTitle').textContent = state.current.title;
  $('welcome').hidden = state.current.messages.length > 0;

  const container = $('messages');
  container.replaceChildren();

  for (const message of state.current.messages) {
    const row = document.createElement('div');
    row.className = 'message ' + message.role;

    const avatar = document.createElement('div');
    avatar.className = 'avatar';
    avatar.textContent = message.role === 'user' ? '☺' : '✳';

    const body = document.createElement('div');
    body.className = 'message-body';

    const label = document.createElement('div');
    label.className = 'message-label';
    label.textContent = message.role === 'user' ? '你' : '学习助手';

    const bubble = document.createElement('div');
    bubble.className = 'bubble';
    if (message.image) {
      const img = document.createElement('img');
      img.src = 'data:image/jpeg;base64,' + message.image;
      img.alt = '上传的题目图片';
      bubble.append(img);
    } else if (message.hadImage) {
      const note = document.createElement('div');
      note.className = 'image-placeholder';
      note.textContent = '曾附图片 · 如需重新看图，请再次上传';
      bubble.append(note);
    }

    // Render simple bold text without interpreting model output as HTML.
    const parts = message.content.split(/(\*\*[^*\n]+\*\*)/g);
    for (const part of parts) {
      if (part.startsWith('**') && part.endsWith('**') && part.length > 4) {
        const strong = document.createElement('strong');
        strong.textContent = part.slice(2, -2);
        bubble.append(strong);
      } else {
        bubble.append(document.createTextNode(part));
      }
    }

    if (message.truncated) {
      bubble.append(document.createTextNode('\n\n（回答达到长度限制，可继续追问。）'));
    }

    body.append(label);

    // 只展示后端实际执行的记录，和模型自己写的回答分开。
    for (const run of message.toolRuns ?? []) {
      const note = document.createElement('div');
      note.className = run.output.error ? 'tool-run error' : 'tool-run';
      note.textContent = `第 ${run.round} 轮 · ${describeToolRun(run)}`;
      body.append(note);
    }

    body.append(bubble);
    row.append(avatar, body);
    container.append(row);
  }

  if (state.sending) {
    const note = document.createElement('p');
    note.className = 'typing';
    note.textContent = '✳  正在思考，图片题可能需要几分钟…';
    container.append(note);
  }

  for (const id of [
    'send',
    'prompt',
    'imageInput',
    'removeImage',
    'newChat',
    'deleteChat',
    'refreshHistory',
  ]) {
    $(id).disabled = state.busy;
  }
  $('chatArea').scrollTop = $('chatArea').scrollHeight;
}

async function prepareImage(file) {
  if (!file.type.startsWith('image/')) {
    throw new Error('请选择图片文件。');
  }

  if (file.size > 20 * 1024 * 1024) {
    throw new Error('图片超过 20 MB，请选择较小的图片。');
  }

  const url = URL.createObjectURL(file);
  try {
    const image = new Image();
    image.src = url;
    await image.decode();

    const scale = Math.min(1, 1600 / Math.max(image.naturalWidth, image.naturalHeight));
    const canvas = document.createElement('canvas');
    canvas.width = Math.max(1, Math.round(image.naturalWidth * scale));
    canvas.height = Math.max(1, Math.round(image.naturalHeight * scale));
    canvas.getContext('2d').drawImage(image, 0, 0, canvas.width, canvas.height);
    return canvas.toDataURL('image/jpeg', 0.85).split(',')[1];
  } finally {
    URL.revokeObjectURL(url);
  }
}

async function send() {
  if (state.busy) {
    return;
  }

  const text = $('prompt').value.trim();
  if (!text && !state.image) {
    return;
  }

  const chat = state.current;
  const message = {
    role: 'user',
    content: text || '请读出图片中的内容，并回答问题。',
    image: state.image,
  };
  chat.messages.push(message);
  clearComposer();
  showStatus();
  state.busy = true;
  state.sending = true;
  render();

  try {
    // 只发送当前问题，可信的历史由服务器按 conversationId 读取。
    const data = await requestJson('/api/chat', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        conversationId: chat.id,
        version: chat.version,
        messages: [message],
      }),
    });

    Object.assign(chat, data.conversation);
    state.chats = state.chats.filter((item) => {
      return item.id !== chat.id;
    });
    state.chats.unshift(data.conversation);

    chat.messages.push({
      role: 'assistant',
      toolRuns: data.toolRuns,
      content: data.answer,
      truncated: data.truncated,
    });
  } catch (error) {
    chat.messages.pop();
    $('prompt').value = text;
    if (message.image) {
      showImage(message.image);
    }
    showStatus(error.message || '连接失败，请检查网络。');
  } finally {
    state.busy = false;
    state.sending = false;
    render();
  }
}

function showImage(image) {
  state.image = image;
  $('previewImage').src = 'data:image/jpeg;base64,' + image;
  $('preview').hidden = false;
}

$('newChat').onclick = newChat;
$('refreshHistory').onclick = () => {
  runHistoryAction(refreshHistory);
};
$('deleteChat').onclick = deleteChat;

$('menu').onclick = () => {
  return sidebar.classList.toggle('open');
};

$('send').onclick = send;

$('prompt').addEventListener('keydown', (event) => {
  if (
    event.key === 'Enter' &&
    !event.shiftKey &&
    !event.isComposing &&
    !/Mobi|iPhone|iPad/i.test(navigator.userAgent)
  ) {
    event.preventDefault();
    send();
  }
});

$('removeImage').onclick = () => {
  state.image = null;
  $('preview').hidden = true;
  $('previewImage').removeAttribute('src');
  $('imageInput').value = '';
};

$('imageInput').onchange = async (event) => {
  if (!event.target.files[0]) {
    return;
  }

  const chat = state.current;
  const file = event.target.files[0];
  try {
    const image = await prepareImage(file);
    if (chat === state.current && event.target.files[0] === file) {
      showImage(image);
    }
  } catch (error) {
    alert(error.message || '无法读取图片，请尝试使用 JPG 或 PNG。');
    event.target.value = '';
  }
};

document.querySelectorAll('[data-prompt]').forEach((button) => {
  button.onclick = () => {
    if (!state.busy) {
      $('prompt').value = button.dataset.prompt;
      $('prompt').focus();
    }
  };
});

runHistoryAction(async () => {
  await refreshHistory(true);
});
